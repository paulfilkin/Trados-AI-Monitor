using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace TradosAIMonitor.Watchdog
{
    class Program
    {
        private static int _parentPid;
        private static string? _snapshotPath;
        private static string? _heartbeatPath;
        private static int _timeoutMs = 8000;

        // Checks run once a second, so this is about how long the application has to write again
        private const int LateHeartbeatLimit = 5;

        static void Main(string[] args)
        {
            try
            {
                Console.WriteLine("=== TradosAIMonitor Watchdog started");

                // Parse command line arguments
                if (!ParseArguments(args))
                {
                    Console.WriteLine("Usage: Watchdog.exe --parent <PID> --snapshot <path> --heartbeat <path> [--timeout <ms>]");
                    return;
                }

                Console.WriteLine($"=== Monitoring parent PID: {_parentPid}");
                Console.WriteLine($"=== Snapshot: {_snapshotPath}");
                Console.WriteLine($"=== Heartbeat: {_heartbeatPath}");
                Console.WriteLine($"=== Timeout: {_timeoutMs}ms");

                // Monitor parent process
                MonitorParent();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Watchdog error: {ex.Message}");
            }
        }

        private static bool ParseArguments(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLower())
                {
                    case "--parent":
                        if (i + 1 < args.Length && int.TryParse(args[i + 1], out _parentPid))
                            i++;
                        break;

                    case "--snapshot":
                        if (i + 1 < args.Length)
                            _snapshotPath = args[++i];
                        break;

                    case "--heartbeat":
                        if (i + 1 < args.Length)
                            _heartbeatPath = args[++i];
                        break;

                    case "--timeout":
                        if (i + 1 < args.Length && int.TryParse(args[i + 1], out _timeoutMs))
                            i++;
                        break;
                }
            }

            return _parentPid > 0 && !string.IsNullOrEmpty(_snapshotPath) && !string.IsNullOrEmpty(_heartbeatPath);
        }

        private static void MonitorParent()
        {
            var heartbeat = new HeartbeatWatch(LateHeartbeatLimit);

            while (true)
            {
                try
                {
                    // Check if parent process still exists
                    if (!IsProcessRunning(_parentPid))
                    {
                        Console.WriteLine($"=== Parent process {_parentPid} has exited");
                        RestoreProxyAndExit("Parent process died");
                        return;
                    }

                    // Check heartbeat file freshness
                    if (heartbeat.IsLost(IsHeartbeatFresh()))
                    {
                        Console.WriteLine("=== Heartbeat timeout detected");
                        RestoreProxyAndExit("Heartbeat timeout");
                        return;
                    }

                    // Sleep for 1 second before next check
                    Thread.Sleep(1000);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"=== Monitor loop error: {ex.Message}");
                    Thread.Sleep(1000);
                }
            }
        }

        private static bool IsProcessRunning(int pid)
        {
            try
            {
                var process = Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsHeartbeatFresh()
        {
            try
            {
                if (!File.Exists(_heartbeatPath))
                {
                    Console.WriteLine("=== Heartbeat file does not exist");
                    return false;
                }

                var lastWriteTime = File.GetLastWriteTimeUtc(_heartbeatPath);
                var age = DateTime.UtcNow - lastWriteTime;

                if (age.TotalMilliseconds > _timeoutMs)
                {
                    Console.WriteLine($"=== Heartbeat age: {age.TotalMilliseconds}ms (timeout: {_timeoutMs}ms)");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error checking heartbeat: {ex.Message}");
                return false;
            }
        }

        private static void RestoreProxyAndExit(string reason)
        {
            Console.WriteLine($"=== Checking proxy settings: {reason}");

            try
            {
                var snapshot = File.Exists(_snapshotPath) ? LoadSnapshot(_snapshotPath) : null;

                switch (ProxyRules.Decide(ReadProxyServer(), snapshot))
                {
                    case ProxyAction.LeaveAlone:
                        Console.WriteLine("=== Proxy is not the monitor's, leaving settings unchanged");
                        break;

                    case ProxyAction.RestoreSnapshot:
                        RestoreProxyState(snapshot!);
                        Console.WriteLine("=== Proxy settings restored successfully");
                        break;

                    case ProxyAction.Clear:
                        Console.WriteLine("=== No usable snapshot, clearing proxy");
                        ClearProxy();
                        break;
                }

                // The logon clean-up stays registered if the monitor's proxy is somehow still set
                if (!ProxyRules.IsMonitorProxy(ReadProxyServer()))
                    RemoveProxyCleanupRunOnce();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error restoring proxy: {ex.Message}");
                // Fallback: just clear proxy
                ClearProxy();
            }

            Console.WriteLine("=== Watchdog exiting");
        }

        private static string? ReadProxyServer()
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
                false);

            return key?.GetValue("ProxyServer") as string;
        }

        private static ProxyState? LoadSnapshot(string path)
        {
            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<ProxyState>(json);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error loading snapshot: {ex.Message}");
                return null;
            }
        }

        private static void RestoreProxyState(ProxyState state)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
                    true);

                if (key != null)
                {
                    key.SetValue("ProxyEnable", state.ProxyEnable);
                    key.SetValue("ProxyServer", state.ProxyServer ?? "");
                    key.SetValue("ProxyOverride", state.ProxyOverride ?? "");
                    key.SetValue("AutoConfigURL", state.AutoConfigURL ?? "");
                }

                BroadcastProxyChanges();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error restoring proxy state: {ex.Message}");
                throw;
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
                    key.SetValue("ProxyEnable", 0);
                    key.SetValue("ProxyServer", "");
                }

                BroadcastProxyChanges();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error clearing proxy: {ex.Message}");
            }
        }

        private static void BroadcastProxyChanges()
        {
            InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); // INTERNET_OPTION_SETTINGS_CHANGED
            InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); // INTERNET_OPTION_REFRESH
        }

        // The application registers the clean-up when monitoring starts; see LogonCleanup
        private static void RemoveProxyCleanupRunOnce()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                    true);

                key?.DeleteValue("TradosAIMonitor_ClearProxy", false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error removing RunOnce: {ex.Message}");
            }
        }

        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
    }
}
