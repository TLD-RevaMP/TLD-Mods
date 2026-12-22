using System;
using System.IO;
using System.Security.Cryptography;

namespace HomebrewRadio.Core
{
    /// A track's fingerprint (decision 3: two players with the same file hear the same song): the audio's length and a
    /// SHA-256 of its first and last 64 KB, tags left out where the format allows (AudioInfo.AudioStart/End), so a
    /// retagged copy still matches. 16 bytes; it says nothing about the file's name or folder. Read on a worker thread.
    public static class Fingerprint
    {
        public const int Edge = 64 * 1024, Size = 16;

        public static byte[] Of(string path, AudioInfo info = null)
        {
            info = info ?? AudioInfo.Read(path);
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long start = Math.Max(0, Math.Min(info.AudioStart, fs.Length));
                long end = info.AudioEnd > start && info.AudioEnd <= fs.Length ? info.AudioEnd : fs.Length;
                long len = end - start;
                using (var sha = SHA256.Create())
                {
                    var lenBytes = BitConverter.GetBytes(len);
                    sha.TransformBlock(lenBytes, 0, 8, null, 0);
                    var head = AudioInfo.ReadAt(fs, start, (int)Math.Min(Edge, len));
                    sha.TransformBlock(head, 0, head.Length, null, 0);
                    if (len > Edge)
                    {
                        long tailStart = Math.Max(start + Edge, end - Edge);
                        var tail = AudioInfo.ReadAt(fs, tailStart, (int)(end - tailStart));
                        sha.TransformBlock(tail, 0, tail.Length, null, 0);
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    var h = new byte[Size];
                    Array.Copy(sha.Hash, h, Size);
                    return h;
                }
            }
        }

        public static string Hex(byte[] f)
        {
            if (f == null) return "";
            var c = new char[f.Length * 2];
            for (int i = 0; i < f.Length; i++) { c[2 * i] = "0123456789abcdef"[f[i] >> 4]; c[2 * i + 1] = "0123456789abcdef"[f[i] & 15]; }
            return new string(c);
        }

        public static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }
    }
}
