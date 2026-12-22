using System;
using System.Diagnostics;
using UnityEngine;

namespace HomebrewRadio
{
    /// The mod's own cost per frame, for Probe.Cost (off unless a test turns it on: one bool check per call when off).
    /// Time from Stopwatch, allocations from GC.GetAllocatedBytesForCurrentThread (main thread only).
    internal static class Cost
    {
        internal const int Runner = 0, SetRadio = 1, Text = 2, Slots = 3;
        internal static bool On;
        internal static readonly long[] Ticks = new long[Slots], Bytes = new long[Slots];
        internal static readonly int[] Calls = new int[Slots];
        internal static int Frames;
        internal static double MaxFrameMs;
        private static int _frame = -1;
        private static long _frameTicks;

        internal static long T0() => On ? Stopwatch.GetTimestamp() : 0;
        internal static long A0() => On ? GC.GetAllocatedBytesForCurrentThread() : 0;

        /// Text runs inside SetRadio: counted on its own, and not again in the frame total.
        internal static void Add(int slot, long t0, long a0)
        {
            if (!On) return;
            long dt = Stopwatch.GetTimestamp() - t0;
            Bytes[slot] += GC.GetAllocatedBytesForCurrentThread() - a0;
            Ticks[slot] += dt; Calls[slot]++;
            if (slot == Text) return;
            int f = Time.frameCount;
            if (f != _frame) { Close(); _frame = f; Frames++; }
            _frameTicks += dt;
        }

        private static void Close()
        {
            double ms = _frameTicks * 1000.0 / Stopwatch.Frequency;
            if (_frame >= 0 && ms > MaxFrameMs) MaxFrameMs = ms;
            _frameTicks = 0;
        }

        internal static void Reset()
        {
            Array.Clear(Ticks, 0, Slots); Array.Clear(Bytes, 0, Slots); Array.Clear(Calls, 0, Slots);
            Frames = 0; MaxFrameMs = 0; _frame = -1; _frameTicks = 0;
        }

        internal static string Report()
        {
            Close();
            int fr = Math.Max(1, Frames);
            var sb = new System.Text.StringBuilder("{\"frames\":").Append(Frames).Append(",\"maxFrameMs\":").Append(MaxFrameMs.ToString("0.000"));
            string[] names = { "runner", "setRadio", "text" };
            for (int i = 0; i < Slots; i++)
                sb.Append(",\"").Append(names[i]).Append("\":{\"msPerFrame\":").Append((Ticks[i] * 1000.0 / Stopwatch.Frequency / fr).ToString("0.0000"))
                  .Append(",\"callsPerFrame\":").Append(((double)Calls[i] / fr).ToString("0.00"))
                  .Append(",\"bytesPerFrame\":").Append(((double)Bytes[i] / fr).ToString("0.0")).Append('}');
            long a = GC.GetAllocatedBytesForCurrentThread(); var junk = new byte[1000]; long b = GC.GetAllocatedBytesForCurrentThread();
            sb.Append(",\"allocCounterWorks\":").Append(b - a >= 1000 && junk.Length == 1000 ? "true" : "false").Append('}');
            return sb.ToString();
        }
    }
}
