using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TradosAIMonitor.ProxyCleanup
{
    /// <summary>
    /// Emergency proxy cleanup tool that runs on next logon via RunOnce registry key.
    /// The application registers it while monitoring, so it runs only if monitoring never ended cleanly.
    /// </summary>
    class Program
    {
        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
        private const int INTERNET_OPTION_REFRESH = 37;

        static void Main(string[] args)
        {
            try
            {
                Console.WriteLine("=== TradosAIMonitor ProxyCleanup started");
                Console.WriteLine("=== Ensuring proxy settings are clear");

                // Clear proxy settings
                ClearProxy();

                Console.WriteLine("=== Proxy cleanup complete");

                // Self-cleanup: remove the RunOnce entry (though Windows does this automatically)
                RemoveRunOnceEntry();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error: {ex.Message}");
            }
        }

        private static void ClearProxy()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
                    true);

                if (key != null)
                {
                    // Check current state
                    var proxyEnable = (int)(key.GetValue("ProxyEnable") ?? 0);
                    var proxyServer = (string)(key.GetValue("ProxyServer") ?? "");

                    Console.WriteLine($"=== Current state: ProxyEnable={proxyEnable}, ProxyServer={proxyServer}");

                    // Only clear if it looks like our proxy is still set
                    if (proxyServer.Contains("127.0.0.1:8888"))
                    {
                        Console.WriteLine("=== TradosAIMonitor proxy detected, clearing");
                        key.SetValue("ProxyEnable", 0);
                        key.SetValue("ProxyServer", "");

                        BroadcastProxyChanges();
                        Console.WriteLine("=== Proxy cleared and changes broadcasted");
                    }
                    else
                    {
                        Console.WriteLine("=== No TradosAIMonitor proxy detected, leaving settings unchanged");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error clearing proxy: {ex.Message}");
                throw;
            }
        }

        private static void BroadcastProxyChanges()
        {
            InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
        }

        private static void RemoveRunOnceEntry()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                    true);

                if (key != null)
                {
                    var value = key.GetValue("TradosAIMonitor_ClearProxy");
                    if (value != null)
                    {
                        key.DeleteValue("TradosAIMonitor_ClearProxy");
                        Console.WriteLine("=== RunOnce entry removed");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error removing RunOnce entry: {ex.Message}");
                // Non-critical, Windows removes it anyway
            }
        }
    }
}
