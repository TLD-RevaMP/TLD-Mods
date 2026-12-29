using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using TvBrowser;

// TV Browser: the browser closing by itself, with the mod's own Browser.cs and the real browser (Linux, no game). A TV wants
// its page all the time; the browser is ended from outside, or its files are damaged, and the mod has to get the page back
// or say why it can't.
//   TVB_CEF=<an unpacked cef-...-linux64 folder> TVB_ARCHIVE=<its files as .tar.bz2, laid out as CEF's> tvrecovery <crash|missing|changed|nocard>
// Without them the test says SKIP and passes, so CI needs no browser.
static class TvBrowserRecoveryTest
{
    static int passed, failed;
    static string root, cef;
    static readonly TvScreen Tv = new TvScreen();
    static readonly Stopwatch Clock = Stopwatch.StartNew();

    static void Verdict(string what, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what + (detail.Length > 0 ? "  | " + detail : "") + $"  [{Clock.Elapsed.TotalSeconds:0} s]");
    }

    /// The game's frames, until `done` (TvScreen.Update's rule: a page unless the browser failed).
    static bool Until(Func<bool> done, float seconds)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            Plugin.Runner.Step();
            Browser.Tick();
            if (Browser.Installed && Browser.Now != Browser.Phase.Failed) { if (Tv.Tab == null) Tv.Tab = Browser.Open(Tv); }
            else if (Tv.Tab != null) { Browser.Close(Tv.Tab); Tv.Tab = null; }
            if (done()) return true;
            Thread.Sleep(15);
        }
        return false;
    }

    /// The start page is on the TV: painted, and not just white.
    static bool Shown() => Tv.Tab != null && Tv.Tab.Ready && Tv.Tab.Painted > 0 && Tv.Tab.Texture?.Data != null && Coloured(Tv.Tab.Texture.Data) > 2000;
    static int Coloured(byte[] p) { int n = 0; for (int i = 0; i < p.Length; i += 4) if (p[i] < 200 || p[i + 1] < 200 || p[i + 2] < 200) n++; return n; }

    static (int Pid, string Line) Host()
    {
        foreach (var d in Directory.GetDirectories("/proc"))
            if (int.TryParse(Path.GetFileName(d), out int pid))
                try
                {
                    string c = File.ReadAllText(d + "/cmdline").Replace('\0', ' ');
                    if (c.Contains(root) && c.Contains("--tvb-control=") && !c.Contains("--type=") && !c.StartsWith("/bin/sh")) return (pid, c);
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
        return (0, "");
    }
    static bool WithCard => !Host().Line.Contains("--disable-gpu");

    [DllImport("libc")] static extern int kill(int pid, int signal);
    static void Crash() { int pid = Host().Pid; if (pid == 0) throw new Exception("no browser to end"); kill(pid, 11); }
    static bool Logged(string text) => Plugin.Log.Lines.Any(l => l.Contains(text));

    static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) if (Path.GetFileName(f) != Recovery.ListName) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) Copy(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static int Main(string[] a)
    {
        string archive = Environment.GetEnvironmentVariable("TVB_ARCHIVE"), unpacked = Environment.GetEnvironmentVariable("TVB_CEF");
        if (string.IsNullOrEmpty(archive) || string.IsNullOrEmpty(unpacked)) { Console.WriteLine("TV Browser recovery test: SKIP (set TVB_CEF and TVB_ARCHIVE to a real browser)"); return 0; }
        root = Path.Combine(Path.GetTempPath(), "tvrecovery-" + Environment.ProcessId);
        string stub = Path.Combine(root, "libkernel32.so");
        Directory.CreateDirectory(root);
        try
        {
            using (var cc = Process.Start("gcc", new[] { "-shared", "-fPIC", "-w", "-o", stub, Path.Combine(AppContext.BaseDirectory, "tvbrowser_wine.c") })) { cc.WaitForExit(); if (cc.ExitCode != 0) return 2; }
            NativeLibrary.SetDllImportResolver(typeof(Browser).Assembly, (name, _, _) => name == "kernel32" ? NativeLibrary.Load(stub) : IntPtr.Zero);
            Browser.CefLinux.Url = "file://" + archive; Browser.CefLinux.Bytes = new FileInfo(archive).Length;
            using (var sha = SHA256.Create()) using (var f = File.OpenRead(archive)) Browser.CefLinux.Sha256 = Convert.ToHexString(sha.ComputeHash(f)).ToLowerInvariant();
            cef = Path.Combine(root, "TvBrowser", Browser.CefLinux.Folder);
            Copy(unpacked, cef);
            string part = a.Length > 0 ? a[0] : "crash";
            if (part == "missing") File.Delete(Path.Combine(cef, "resources.pak"));
            Plugin.GraphicsCard.Value = part != "nocard";
            Browser.Init(root);
            switch (part) { case "crash": Crashes(); break; case "missing": Missing(); break; case "changed": Changed(); break; case "nocard": NoCard(); break; }
        }
        finally
        {
            Browser.Shutdown();
            Thread.Sleep(1500);
            foreach (var l in Plugin.Log.Lines) Console.WriteLine("   log: " + l);
            Verdict("nothing keeps running", Host().Pid == 0);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
        Console.WriteLine($"TV Browser recovery: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Crashes()
    {
        Verdict("the page shows, drawn with the graphics card", Until(Shown, 40) && WithCard, Browser.Describe());
        Crash(); var sw = Stopwatch.StartNew();
        Verdict("ended right after starting: back by itself, without the graphics card", Until(() => Tv.Lost == 1 && Shown(), 40) && !WithCard, $"{sw.Elapsed.TotalSeconds:0.0} s, {Coloured(Tv.Tab.Texture.Data)} coloured dots");
        Verdict("the log says why", Logged("the browser closed") && Logged("with the graphics card") && Logged("its files: unknown"));
        Crash();
        Verdict("again, its files never listed: downloaded again", Until(() => Browser.Now == Browser.Phase.Downloading, 20), Browser.Status);
        Verdict("and the page shows", Until(Shown, 120) && File.Exists(Path.Combine(cef, Recovery.ListName)), Browser.Describe());
        Crash();
        Verdict("a third time: it gives up and says so", Until(() => Browser.Now == Browser.Phase.Failed, 30), Browser.Status);
        int starts = Browser.Starts;
        Until(() => false, 5);
        Verdict("and starts nothing by itself", Browser.Starts == starts && Host().Pid == 0);
        Browser.Retry();
        Verdict("the player's own retry: the page shows, with the graphics card again", Until(Shown, 40) && WithCard, Browser.Describe());
    }

    static void Missing()
    {
        Verdict("a missing file is noticed before a start", Until(() => Browser.Now == Browser.Phase.Downloading, 10) && Browser.Starts == 0 && Logged("resources.pak is missing"), Browser.Status);
        Verdict("downloaded again, the page shows", Until(Shown, 120) && File.Exists(Path.Combine(cef, "resources.pak")), Browser.Describe());
    }

    static void Changed()
    {
        // the list as an unpacking by this version leaves it
        var lines = Browser.CefLinux.Files.Select(f => f.StartsWith("Resources/locales/") ? "locales/" + Path.GetFileName(f) : Path.GetFileName(f)).Select(n =>
        { var b = File.ReadAllBytes(Path.Combine(cef, n)); return Recovery.Line(n, b.Length, SHA256.HashData(b)); }).ToArray();
        File.WriteAllLines(Path.Combine(cef, Recovery.ListName), lines);
        Verdict("the page shows", Until(Shown, 40), Browser.Describe());
        using (var f = new FileStream(Path.Combine(cef, "chrome_200_percent.pak"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { f.Position = 500000; int b = f.ReadByte(); f.Position = 500000; f.WriteByte((byte)(b ^ 1)); }
        Crash();
        Verdict("one changed byte is found and the browser downloaded again", Until(() => Browser.Now == Browser.Phase.Downloading, 20) && Logged("chrome_200_percent.pak was changed"));
        Verdict("the page shows, still with the graphics card", Until(Shown, 120) && WithCard, Browser.Describe());
    }

    static void NoCard()
    {
        Verdict("the setting: drawn without the graphics card from the start", Until(Shown, 40) && !WithCard, Browser.Describe());
        // a browser that can't start at all: its program file replaced by nonsense of the same size
        File.WriteAllBytes(Path.Combine(cef, "libcef.so"), new byte[1 << 20]);
        Crash();
        Verdict("a broken program: downloaded again", Until(() => Browser.Now == Browser.Phase.Downloading, 80), Browser.Status);
        Verdict("the page shows", Until(Shown, 120), Browser.Describe());
    }
}

// The parts of the mod and of Unity that Browser.cs and Tab.cs name.
namespace TvBrowser
{
    internal sealed class Entry<T> { public T Value; public Entry(T v) { Value = v; } }
    internal enum Key { U }
    internal sealed class Logger
    {
        public readonly List<string> Lines = new List<string>();
        public void LogInfo(object o) { lock (Lines) Lines.Add("info    " + o); }
        public void LogWarning(object o) { lock (Lines) Lines.Add("warning " + o); }
        public void LogError(object o) { lock (Lines) Lines.Add("error   " + o); }
    }
    internal sealed class Runner
    {
        private readonly List<IEnumerator> _all = new List<IEnumerator>();
        public void StartCoroutine(IEnumerator e) => _all.Add(e);
        public void Step() { for (int i = _all.Count - 1; i >= 0; i--) if (!_all[i].MoveNext()) _all.RemoveAt(i); }
    }
    internal static class Plugin
    {
        public const string Version = "test";
        public static readonly Logger Log = new Logger();
        public static readonly Runner Runner = new Runner();
        public static readonly Entry<int> Fps = new Entry<int>(60);
        public static readonly Entry<bool> Autoplay = new Entry<bool>(true), GraphicsCard = new Entry<bool>(true);
        public static readonly Entry<Key> FocusKey = new Entry<Key>(Key.U);
    }
    internal sealed class TvScreen
    {
        public Tab Tab; public int Lost;
        public void TabLost(Tab t) { if (t == Tab) { Tab = null; Lost++; } }
        public void TabReady(Tab t) => t.ShowHome();
        public void PopupOpened(Tab t, string url) { }
    }
}
namespace UnityEngine
{
    public struct Vector3 { public float x, y, z; public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; } }
    public struct Quaternion { public float x, y, z, w; public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; } public static Quaternion identity => new Quaternion(0, 0, 0, 1); }
    public struct Color { public float r, g, b, a; public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; } }
    public static class Mathf { public static float Sqrt(float v) => (float)Math.Sqrt(v); public static float Clamp01(float v) => Math.Clamp(v, 0f, 1f); }
    public static class Time { private static readonly Stopwatch S = Stopwatch.StartNew(); public static float realtimeSinceStartup => (float)S.Elapsed.TotalSeconds; }
    public static class SystemInfo { public const string operatingSystem = "Windows 10  (10.0.19045) 64bit", graphicsDeviceName = "a card", graphicsDeviceVersion = "Direct3D 11.0"; }
    public enum TextureFormat { BGRA32 }
    public enum TextureWrapMode { Clamp }
    public class Object { public string name; public static void Destroy(Object o) { } }
    public class Texture2D : Object
    {
        public TextureWrapMode wrapMode; public byte[] Data;
        public Texture2D(int w, int h, TextureFormat f, bool mips) { }
        public void LoadRawTextureData(byte[] d) => Data = (byte[])d.Clone();
        public void Apply(bool mips) { }
    }
}
namespace UnityEngine.Networking
{
    public sealed class DownloadHandlerFile { public readonly string Path; public bool removeFileOnAbort; public DownloadHandlerFile(string p) { Path = p; } }
    public sealed class Operation { public bool isDone = true; }
    public sealed class UnityWebRequest : IDisposable
    {
        public const string kHttpVerbGET = "GET";
        public enum Result { Success, ConnectionError }
        public Result result; public string error; public ulong downloadedBytes;
        private readonly string _from, _to;
        public UnityWebRequest(string url, string verb, DownloadHandlerFile to, object upload) { _from = new Uri(url).LocalPath; _to = to.Path; }
        public Operation SendWebRequest() { File.Copy(_from, _to, true); downloadedBytes = (ulong)new FileInfo(_to).Length; return new Operation(); }
        public void Dispose() { }
    }
}
