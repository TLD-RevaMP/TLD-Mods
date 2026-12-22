using System;
using System.IO;
using System.Runtime.InteropServices;

namespace RoadSigns
{
    /// For the cost probes: was a slow step our work, or was the main thread off the CPU? Per step, the thread's CPU time
    /// (Windows' thread clocks, as Wine gives them: their resolution is checked by Probe.CpuCheck) and its Linux context
    /// switches (/proc/thread-self/status through Wine's Z: drive: voluntary = it waited, e.g. on a lock or the disk;
    /// involuntary = the system took the CPU away). Main thread only; off unless a probe turns it on.
    public static class CpuClock
    {
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr h, out ulong cycles);

        public static bool On;
        static FileStream _status;
        static readonly byte[] _buf = new byte[4096];
        static bool _statusBroken, _timesBroken, _cyclesBroken;

        public struct Mark { public long Cpu100ns; public ulong Cycles; public long Vol, Invol; }

        public static Mark Now()
        {
            var m = new Mark { Vol = -1, Invol = -1, Cpu100ns = -1 };
            if (!_timesBroken)
                try { if (GetThreadTimes(GetCurrentThread(), out _, out _, out long k, out long u)) m.Cpu100ns = k + u; else _timesBroken = true; }
                catch { _timesBroken = true; }
            if (!_cyclesBroken)
                try { if (!QueryThreadCycleTime(GetCurrentThread(), out m.Cycles)) _cyclesBroken = true; }
                catch { _cyclesBroken = true; }
            if (!_statusBroken)
                try
                {
                    if (_status == null) _status = new FileStream(@"Z:\proc\thread-self\status", FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
                    _status.Seek(0, SeekOrigin.Begin);
                    int n = 0, r;
                    while (n < _buf.Length && (r = _status.Read(_buf, n, _buf.Length - n)) > 0) n += r;
                    m.Vol = Field(n, "voluntary_ctxt_switches:");
                    m.Invol = Field(n, "nonvoluntary_ctxt_switches:");
                }
                catch { _statusBroken = true; }
            return m;
        }

        /// The number after `name` in the status text (no strings made: it runs per step).
        static long Field(int n, string name)
        {
            for (int i = 0; i + name.Length < n; i++)
            {
                if (i > 0 && _buf[i - 1] != (byte)'\n') continue;
                int k = 0;
                while (k < name.Length && _buf[i + k] == (byte)name[k]) k++;
                if (k < name.Length) continue;
                int p = i + k; long v = 0;
                while (p < n && (_buf[p] == (byte)' ' || _buf[p] == (byte)'\t')) p++;
                while (p < n && _buf[p] >= (byte)'0' && _buf[p] <= (byte)'9') v = v * 10 + (_buf[p++] - (byte)'0');
                return v;
            }
            return -1;
        }

        /// A step's own numbers: CPU ms (Windows thread times; -1 unknown), cycles, switches.
        public static string Delta(Mark a, Mark b) =>
            "cpu " + (a.Cpu100ns < 0 || b.Cpu100ns < 0 ? "?" : ((b.Cpu100ns - a.Cpu100ns) / 10000.0).ToString("F2")) +
            " ms, cycles " + ((b.Cycles - a.Cycles) / 1000) + "k, switches " + (b.Vol - a.Vol) + "+" + (b.Invol - a.Invol);

        public static bool Switched(Mark a, Mark b) => b.Vol != a.Vol || b.Invol != a.Invol;
    }
}
