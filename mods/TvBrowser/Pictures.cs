using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace TvBrowser
{
    /// A page's pictures, read from the memory tvbrowser-host paints them into (Host/host.cc has the layout): raw BGRA,
    /// rows bottom up, so a picture goes onto a texture as it is. Nothing is encoded or sent on the way.
    internal sealed class Pictures : IDisposable
    {
        public const int Magic = 0x31425654, Slots = 3, Header = 64, SlotHeader = 16;

        private IntPtr _view, _mapping, _file;
        private int _last;
        private readonly int _bytes;

        public readonly int Width, Height;

        private Pictures(int width, int height) { Width = width; Height = height; _bytes = width * height * 4; }

        /// The Linux program's memory, a file (its Windows path), or the Windows program's, a named mapping.
        public static Pictures Open(string path, string name, int width, int height)
        {
            var p = new Pictures(width, height);
            try
            {
                if (path != null)
                {
                    p._file = CreateFile(path, 0xC0000000u /* read, write */, 7 /* shared */, IntPtr.Zero, 3 /* existing */, 0, IntPtr.Zero);
                    if (p._file == new IntPtr(-1)) throw new IOException("couldn't open the page's picture memory (error " + Marshal.GetLastWin32Error() + ")");
                    p._mapping = CreateFileMapping(p._file, IntPtr.Zero, 4 /* read, write */, 0, 0, null);
                    if (p._mapping != IntPtr.Zero) p._view = MapViewOfFile(p._mapping, 6 /* read, write */, 0, 0, UIntPtr.Zero);
                }
                else
                {
                    p._mapping = OpenFileMapping(4 /* read */, false, name);
                    if (p._mapping != IntPtr.Zero) p._view = MapViewOfFile(p._mapping, 4, 0, 0, UIntPtr.Zero);
                }
                if (p._view == IntPtr.Zero) throw new IOException("couldn't map the page's picture memory (error " + Marshal.GetLastWin32Error() + ")");
                if (!Fits(p._view, width, height)) throw new IOException("the page's picture memory isn't laid out as expected");
                return p;
            }
            catch { p.Dispose(); throw; }
        }

        internal static bool Fits(IntPtr at, int width, int height) =>
            Marshal.ReadInt32(at, 0) == Magic && Marshal.ReadInt32(at, 4) == width && Marshal.ReadInt32(at, 8) == height && Marshal.ReadInt32(at, 12) == Slots;

        /// Pictures the browser has painted so far.
        public int Count => _view == IntPtr.Zero ? 0 : Marshal.ReadInt32(_view, 20);

        /// The newest picture into `into` (width * height * 4 bytes), if there is one not read yet.
        public bool Read(byte[] into) => _view != IntPtr.Zero && Read(_view, _bytes, ref _last, into);

        /// The same over any memory laid out so (the unit test's). A picture being written over while it is copied is
        /// left for the next call: its slot's sequence number is odd, or changed.
        internal static bool Read(IntPtr at, int bytes, ref int last, byte[] into)
        {
            int count = Marshal.ReadInt32(at, 20);
            if (count == last || into.Length != bytes) return false;
            Thread.MemoryBarrier();
            int slot = Marshal.ReadInt32(at, 16);
            if (slot < 0 || slot >= Slots) return false;
            int from = Header + slot * (SlotHeader + bytes);
            int before = Marshal.ReadInt32(at, from);
            if ((before & 1) != 0) return false;
            Thread.MemoryBarrier();
            Marshal.Copy(IntPtr.Add(at, from + SlotHeader), into, 0, bytes);
            Thread.MemoryBarrier();
            if (Marshal.ReadInt32(at, from) != before) return false;
            last = count;
            return true;
        }

        public void Dispose()
        {
            if (_view != IntPtr.Zero) UnmapViewOfFile(_view);
            if (_mapping != IntPtr.Zero) CloseHandle(_mapping);
            if (_file != IntPtr.Zero && _file != new IntPtr(-1)) CloseHandle(_file);
            _view = _mapping = _file = IntPtr.Zero;
        }

        [DllImport("kernel32", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32", EntryPoint = "CreateFileMappingW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileMapping(IntPtr file, IntPtr security, uint protect, uint sizeHigh, uint sizeLow, string name);
        [DllImport("kernel32", EntryPoint = "OpenFileMappingW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);
        [DllImport("kernel32", SetLastError = true)] private static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint offsetHigh, uint offsetLow, UIntPtr bytes);
        [DllImport("kernel32")] private static extern bool UnmapViewOfFile(IntPtr view);
        [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);
    }
}
