using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace HomebrewRadio.Core
{
    /// The optional converter (decision 4): ffmpeg, downloaded only when the player turns the converter on. Two uses:
    ///  - a music file the game can't play (m4a, wma, opus...) converted once to an Ogg Vorbis copy in the cache;
    ///  - an Ogg or AAC internet stream decoded live: the stream's bytes into ffmpeg's stdin, 16-bit PCM out of its stdout.
    /// Plain .NET (Process): the game runs it as a Windows program under Proton, the tests run a Linux ffmpeg.
    public static class Ffmpeg
    {
        /// The ffmpeg program to use, or null: the converter is off or not downloaded.
        public static volatile string Path;
        public static bool Available => !string.IsNullOrEmpty(Path) && File.Exists(Path);

        public const int PcmRate = 44100, PcmChannels = 2;

        /// Converts `src` to an Ogg Vorbis file `dst` (written as dst.part, renamed when done); its tags are kept. Returns
        /// null on success, else why not. Blocking: call it on a worker thread.
        public static string ConvertFile(string src, string dst, int timeoutMs = 10 * 60 * 1000)
        {
            if (!Available) return "no converter";
            string part = dst + ".part.ogg";
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            var psi = Start("-nostdin -hide_banner -loglevel error -y -i " + Q(src) + " -vn -map 0:a:0 -c:a libvorbis -q:a 5 -ar " + PcmRate + " " + Q(part));
            using (var p = Process.Start(psi))
            {
                p.PriorityClass = ProcessPriorityClass.BelowNormal;
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return "took too long"; }
                string err = errTask.Wait(5000) ? errTask.Result : "";
                if (p.ExitCode != 0 || !File.Exists(part)) return "ffmpeg: " + First(err);
            }
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(part, dst);
            return null;
        }

        /// A running stream decode: write the stream's audio bytes to Input; ReadPcm gives floats (interleaved stereo).
        public sealed class Pipe : IDisposable
        {
            private readonly Process _p;
            private readonly Thread _err;
            public Stream Input => _p.StandardInput.BaseStream;
            public string LastError = "";
            private readonly byte[] _bytes = new byte[8192];

            internal Pipe(Process p)
            {
                _p = p;
                _err = new Thread(() =>
                {
                    try { string l; while ((l = p.StandardError.ReadLine()) != null) if (l.Trim().Length > 0) LastError = l.Trim(); } catch { }
                }) { IsBackground = true, Name = "HomebrewRadio ffmpeg log" };
                _err.Start();
            }

            /// Up to count floats; 0 when ffmpeg ended.
            public int ReadPcm(float[] buf, int count)
            {
                int want = Math.Min(count * 2, _bytes.Length) & ~1;
                int n = _p.StandardOutput.BaseStream.Read(_bytes, 0, want);
                if (n <= 0) return 0;
                if ((n & 1) == 1) { int m = _p.StandardOutput.BaseStream.Read(_bytes, n, 1); if (m > 0) n++; else n--; }
                for (int i = 0; i < n / 2; i++) buf[i] = (short)(_bytes[2 * i] | _bytes[2 * i + 1] << 8) / 32768f;
                return n / 2;
            }

            public void Dispose()
            {
                try { _p.StandardInput.Close(); } catch { }
                try { if (!_p.HasExited) _p.Kill(); } catch { }
                try { _p.Dispose(); } catch { }
            }
        }

        /// Starts ffmpeg decoding whatever audio arrives on its stdin (Ogg, AAC/ADTS, MP3...) to 44.1 kHz stereo PCM.
        public static Pipe StartPipe()
        {
            if (!Available) return null;
            var psi = Start("-nostdin -hide_banner -loglevel error -i pipe:0 -vn -f s16le -acodec pcm_s16le -ac " + PcmChannels + " -ar " + PcmRate + " pipe:1");
            psi.RedirectStandardInput = true;
            psi.Arguments = psi.Arguments.Replace("-nostdin ", "");   // stdin is the stream here
            var p = Process.Start(psi);
            try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
            return new Pipe(p);
        }

        /// Copies the stream into the pipe on a thread of its own until either ends or `stop` says so.
        public static Thread Feed(Stream from, Pipe to, Func<bool> stop)
        {
            var t = new Thread(() =>
            {
                var b = new byte[8192];
                try
                {
                    int n;
                    while (!stop() && (n = from.Read(b, 0, b.Length)) > 0) to.Input.Write(b, 0, n);
                }
                catch { }
                try { to.Input.Close(); } catch { }
            }) { IsBackground = true, Name = "HomebrewRadio ffmpeg feed" };
            t.Start();
            return t;
        }

        private static ProcessStartInfo Start(string args) => new ProcessStartInfo(Path, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };

        private static string Q(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";
        private static string First(string s) { s = (s ?? "").Trim(); int n = s.IndexOf('\n'); return (n > 0 ? s.Substring(0, n) : s).Trim(); }
    }
}
