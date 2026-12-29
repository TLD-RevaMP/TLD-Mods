using System;
using System.Diagnostics;
using System.IO;

namespace TvBrowser
{
    /// Windows only: lets Chromium's sandbox read the browser's folder.
    ///
    /// Chromium runs its graphics process in an app container, which may only read what is open to "all (restricted)
    /// application packages". Program Files is; a Steam library anywhere else (D:\SteamLibrary) isn't, and there the
    /// graphics process ends with "a DLL wasn't found" (0xC0000135) and takes the browser with it, with the graphics card or
    /// without. CEF's own build files give the folder that right with icacls (SET_LPAC_ACLS); so does the mod.
    internal static class SandboxAccess
    {
        /// ALL RESTRICTED APPLICATION PACKAGES and ALL APPLICATION PACKAGES: reading and running, nothing more.
        public const string Grants = "/grant \"*S-1-15-2-2:(OI)(CI)(RX)\" \"*S-1-15-2-1:(OI)(CI)(RX)\"";

        public static string Arguments(string dir) => "\"" + dir.TrimEnd('\\', '/') + "\" " + Grants + " /T /C /Q";

        /// Null when it worked, or why not. Not on the game's thread: it waits for icacls (a moment, 20 files).
        public static string Allow(string dir, string icacls = null)
        {
            try
            {
                icacls = icacls ?? Path.Combine(Environment.SystemDirectory, "icacls.exe");
                using (var p = Process.Start(new ProcessStartInfo(icacls, Arguments(dir)) { UseShellExecute = false, CreateNoWindow = true }))
                {
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return "icacls took too long"; }
                    return p.ExitCode == 0 ? null : "icacls ended with code " + p.ExitCode;
                }
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
