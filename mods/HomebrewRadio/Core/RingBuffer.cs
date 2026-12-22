using System;

namespace HomebrewRadio.Core
{
    /// Decoded samples between the stream's worker thread (writes) and Unity's audio thread (the stream clip's reader
    /// callback reads; M0b: it runs on its own thread). A lock: both sides move thousands of samples per call, rarely.
    public sealed class RingBuffer
    {
        private readonly float[] _data;
        private int _read, _count;
        private readonly object _lock = new object();

        public RingBuffer(int capacity) { _data = new float[Math.Max(1, capacity)]; }

        public int Capacity => _data.Length;
        public int Available { get { lock (_lock) return _count; } }
        public int Free { get { lock (_lock) return _data.Length - _count; } }

        /// Writes as much as fits; returns how many were written.
        public int Write(float[] src, int offset, int count)
        {
            lock (_lock)
            {
                int n = Math.Min(count, _data.Length - _count);
                int w = (_read + _count) % _data.Length;
                int first = Math.Min(n, _data.Length - w);
                Array.Copy(src, offset, _data, w, first);
                if (n > first) Array.Copy(src, offset + first, _data, 0, n - first);
                _count += n;
                return n;
            }
        }

        /// Reads up to count; returns how many were read (the caller fills the rest with silence).
        public int Read(float[] dst, int offset, int count)
        {
            lock (_lock)
            {
                int n = Math.Min(count, _count);
                int first = Math.Min(n, _data.Length - _read);
                Array.Copy(_data, _read, dst, offset, first);
                if (n > first) Array.Copy(_data, 0, dst, offset + first, n - first);
                _read = (_read + n) % _data.Length;
                _count -= n;
                return n;
            }
        }

        public void Clear() { lock (_lock) { _read = 0; _count = 0; } }
    }
}
