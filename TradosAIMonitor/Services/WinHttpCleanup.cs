using System;
using System.Diagnostics;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Clears a WinHTTP proxy that version 1.3.2 or earlier left pointing at the monitor.
    /// The application no longer sets the WinHTTP proxy: Trados Studio's calls use the Windows proxy.
    /// </summary>
    public static class WinHttpCleanup
    {
        private const string MONITOR_ADDRESS = "127.0.0.1:8888";

        /// <summary>
        /// Looks for the address only, because the rest of what netsh prints is in the language of Windows.
        /// </summary>
        public static bool IsMonitorProxy(string? netshOutput)
        {
            return netshOutput != null && netshOutput.Contains(MONITOR_ADDRESS, StringComparison.Ordinal);
        }

        /// <summary>
        /// Asks for elevation only when there is something to clear. Returns false if it is still there afterwards.
        /// </summary>
        public static bool ClearLeftover()
        {
            if (!IsMonitorProxy(ReadProxy()))
                return true;

            LogManager.Warn("The WinHTTP proxy still points at the monitor - clearing it");

            try
            {
                var processInfo = new ProcessStartInfo
                {
                    FileName = "netsh",
                    Arguments = "winhttp reset proxy",
                    UseShellExecute = true,  // Required for Verb = "runas"
                    CreateNoWindow = true,
                    Verb = "runas"  // Triggers UAC prompt
                };

                using var process = Process.Start(processInfo);
                process?.WaitForExit();
            }
            catch (Exception ex)
            {
                // Refusing the elevation prompt arrives here too
                LogManager.Error(ex, "Error clearing the WinHTTP proxy");
                return false;
            }

            if (IsMonitorProxy(ReadProxy()))
            {
                LogManager.Error("The WinHTTP proxy still points at the monitor after the reset");
                return false;
            }

            LogManager.Info("WinHTTP proxy cleared");
            return true;
        }

        private static string? ReadProxy()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "netsh",
                    Arguments = "winhttp show proxy",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };

                using var process = Process.Start(psi);
                if (process != null)
                {
                    var output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit();
                    return output;
                }
            }
            catch (Exception ex)
            {
                LogManager.Warn($"Failed to check WinHTTP proxy: {ex.Message}");
            }

            return null;
        }
    }
}
