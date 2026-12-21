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
                    if (!IsHeartbeatFresh())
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
            Console.WriteLine($"=== Restoring proxy settings: {reason}");

            try
            {
                // Restore proxy from snapshot
                if (File.Exists(_snapshotPath))
                {
                    var snapshot = LoadSnapshot(_snapshotPath);
                    if (snapshot != null)
                    {
                        RestoreProxyState(snapshot);
                        Console.WriteLine("=== Proxy settings restored successfully");

                        // Set RunOnce registry key as safety net
                        SetProxyCleanupRunOnce();
                    }
                    else
                    {
                        Console.WriteLine("=== Failed to load snapshot, clearing proxy");
                        ClearProxy();
                    }
                }
                else
                {
                    Console.WriteLine("=== Snapshot file not found, clearing proxy");
                    ClearProxy();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error restoring proxy: {ex.Message}");
                // Fallback: just clear proxy
                ClearProxy();
            }

            Console.WriteLine("=== Watchdog exiting");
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

        private static void SetProxyCleanupRunOnce()
        {
            try
            {
                var cleanupPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ProxyCleanup.exe");
                
                if (!File.Exists(cleanupPath))
                {
                    Console.WriteLine("=== ProxyCleanup.exe not found, skipping RunOnce");
                    return;
                }

                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                    true);

                if (key != null)
                {
                    key.SetValue("TradosAIMonitor_ClearProxy", $"\"{cleanupPath}\"");
                    Console.WriteLine("=== RunOnce registry key set for next logon");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== Error setting RunOnce: {ex.Message}");
            }
        }

        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        // Simple proxy state class matching the snapshot format
        private class ProxyState
        {
            public int ProxyEnable { get; set; }
            public string? ProxyServer { get; set; }
            public string? ProxyOverride { get; set; }
            public string? AutoConfigURL { get; set; }
            public string? WinHttpProxy { get; set; }
            public DateTime CapturedAt { get; set; }
        }
    }
}
