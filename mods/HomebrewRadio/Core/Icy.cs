using System;
using System.IO;
using System.Text;

namespace HomebrewRadio.Core
{
    /// Shoutcast/Icecast "ICY" metadata: asked for with the request header Icy-MetaData: 1, the server answers with
    /// icy-metaint: N and then puts a metadata block after every N audio bytes (one length byte × 16, then text such as
    /// StreamTitle='Artist - Title';). This splits the audio from the metadata as bytes arrive.
    public sealed class IcyDemux
    {
        public const int MaxMetaInt = 1 << 20;
        private readonly int _metaInt;
        private int _untilMeta;
        private int _metaLeft = -1;      // -1: reading audio; 0..: bytes of the metadata block still to come
        private readonly MemoryStream _meta = new MemoryStream();

        /// The newest StreamTitle (null until one arrives).
        public string Title { get; private set; }
        /// Bumped each time a new title arrives.
        public int TitleVersion { get; private set; }

        /// metaInt 0: the server sends no metadata, everything is audio.
        public IcyDemux(int metaInt)
        {
            _metaInt = metaInt > 0 && metaInt <= MaxMetaInt ? metaInt : 0;
            _untilMeta = _metaInt;
        }

        /// Reads the icy-metaint header's value ("8192"), 0 when missing or unusable.
        public static int MetaInt(string header) =>
            int.TryParse(header?.Trim(), out int n) && n > 0 && n <= MaxMetaInt ? n : 0;

        /// Feeds bytes from the network; the audio bytes among them are written to `audio`.
        public void Feed(byte[] buf, int off, int count, Stream audio)
        {
            if (_metaInt == 0) { audio.Write(buf, off, count); return; }
            int end = off + count;
            while (off < end)
            {
                if (_metaLeft == -1)
                {
                    int n = Math.Min(_untilMeta, end - off);
                    audio.Write(buf, off, n);
                    off += n; _untilMeta -= n;
                    if (_untilMeta == 0) _metaLeft = -2;   // the length byte comes next
                    continue;
                }
                if (_metaLeft == -2)
                {
                    _metaLeft = buf[off++] * 16;
                    _meta.SetLength(0);
                    if (_metaLeft == 0) { _metaLeft = -1; _untilMeta = _metaInt; }
                    continue;
                }
                if (_metaLeft > 0)
                {
                    int n = Math.Min(_metaLeft, end - off);
                    _meta.Write(buf, off, n);
                    off += n; _metaLeft -= n;
                    if (_metaLeft == 0)
                    {
                        var t = ParseTitle(Decode(_meta.ToArray()));
                        if (t != null && t != Title) { Title = t; TitleVersion++; }
                        _metaLeft = -1; _untilMeta = _metaInt;
                    }
                }
            }
        }

        /// The StreamTitle from a metadata block; null when it has none. An empty title stays empty ("" = nothing playing).
        public static string ParseTitle(string meta)
        {
            if (meta == null) return null;
            const string key = "StreamTitle='";
            int i = meta.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return null;
            i += key.Length;
            // the value ends at "';" (a title can hold quotes and semicolons), else at the last quote
            int e = meta.IndexOf("';", i, StringComparison.Ordinal);
            if (e < 0) e = meta.LastIndexOf('\'');
            if (e < i) return null;
            return meta.Substring(i, e - i).Trim();
        }

        /// Metadata is supposed to be Latin-1 but often is UTF-8: UTF-8 when it decodes cleanly.
        static string Decode(byte[] b)
        {
            int n = Array.IndexOf(b, (byte)0);
            if (n < 0) n = b.Length;
            try { return new UTF8Encoding(false, true).GetString(b, 0, n); }
            catch (DecoderFallbackException)
            {
                var sb = new StringBuilder(n);
                for (int i = 0; i < n; i++) sb.Append((char)b[i]);
                return sb.ToString();
            }
        }
    }
}
