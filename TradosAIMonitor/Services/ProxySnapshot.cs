using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Captures and restores Windows system proxy configuration.
    /// Handles both WinINet (IE/Edge) and WinHTTP settings.
    /// </summary>
    public class ProxySnapshot
    {
        public class ProxyState
        {
            public int ProxyEnable { get; set; }
            public string ProxyServer { get; set; } = string.Empty;
            public string ProxyOverride { get; set; } = string.Empty;
            public string AutoConfigURL { get; set; } = string.Empty;
            public string WinHttpProxy { get; set; } = string.Empty;
            public DateTime CapturedAt { get; set; }
        }

        private const string REGISTRY_PATH = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
        private const int INTERNET_OPTION_REFRESH = 37;

        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        /// <summary>
        /// Captures current proxy state and saves to JSON file.
        /// </summary>
        public static ProxyState TakeSnapshot()
        {
            var state = new ProxyState
            {
                CapturedAt = DateTime.Now
            };

            try
            {
                // Read WinINet settings from registry
                using var key = Registry.CurrentUser.OpenSubKey(REGISTRY_PATH, false);
                if (key != null)
                {
                    state.ProxyEnable = (int)(key.GetValue("ProxyEnable") ?? 0);
                    state.ProxyServer = (string)(key.GetValue("ProxyServer") ?? string.Empty);
                    state.ProxyOverride = (string)(key.GetValue("ProxyOverride") ?? string.Empty);
                    state.AutoConfigURL = (string)(key.GetValue("AutoConfigURL") ?? string.Empty);

                    // If ProxyServer contains our proxy, clear it (orphaned from previous crash)
                    if (state.ProxyServer.Contains("127.0.0.1:8888"))
                    {
                        LogManager.Warn("ProxyServer contains our proxy (orphaned) - clearing for snapshot");
                        state.ProxyServer = string.Empty;
                        state.ProxyEnable = 0;
                    }
                }

                // Capture WinHTTP settings
                state.WinHttpProxy = GetWinHttpProxy();

                LogManager.Info($"Proxy snapshot taken: Enable={state.ProxyEnable}, Server={state.ProxyServer}, PAC={state.AutoConfigURL}");
            }
            catch (Exception ex)
            {
                LogManager.Info($"Error taking proxy snapshot: {ex.Message}");
                throw;
            }

            return state;
        }

        /// <summary>
        /// Saves proxy state to JSON file.
        /// </summary>
        public static void SaveSnapshot(ProxyState state, string filePath)
        {
            try
            {
                var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(filePath, json);
                LogManager.Info($"Snapshot saved to: {filePath}");
            }
            catch (Exception ex)
            {
                LogManager.Info($"Error saving snapshot: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Loads proxy state from JSON file.
        /// </summary>
        public static ProxyState? LoadSnapshot(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    LogManager.Info($"Snapshot file not found: {filePath}");
                    return null;
                }

                var json = File.ReadAllText(filePath);
                var state = JsonSerializer.Deserialize<ProxyState>(json);
                LogManager.Info($"Snapshot loaded from: {filePath}");
                return state;
            }
            catch (Exception ex)
            {
                LogManager.Info($"Error loading snapshot: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Restores proxy state from snapshot file.
        /// </summary>
        public static bool RestoreSnapshot(string filePath)
        {
            var state = LoadSnapshot(filePath);
            if (state == null)
                return false;

            return RestoreState(state);
        }

        /// <summary>
        /// Restores proxy state to registry and WinHTTP.
        /// </summary>
        public static bool RestoreState(ProxyState state)
        {
            try
            {
                LogManager.Info($"Restoring proxy state: Enable={state.ProxyEnable}, Server={state.ProxyServer}");

                // Restore WinINet settings
                using var key = Registry.CurrentUser.OpenSubKey(REGISTRY_PATH, true);
                if (key != null)
                {
                    key.SetValue("ProxyEnable", state.ProxyEnable);
                    key.SetValue("ProxyServer", state.ProxyServer);
                    key.SetValue("ProxyOverride", state.ProxyOverride);
                    key.SetValue("AutoConfigURL", state.AutoConfigURL);
                }

                // Restore WinHTTP if it was configured
                if (!string.IsNullOrWhiteSpace(state.WinHttpProxy))
                {
                    SetWinHttpProxy(state.WinHttpProxy);
                }

                // Notify Windows of changes
                BroadcastProxyChanges();

                LogManager.Info("Proxy state restored successfully");
                return true;
            }
            catch (Exception ex)
            {
                LogManager.Info($"Error restoring proxy state: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Broadcasts proxy changes to Windows and running applications.
        /// </summary>
        public static void BroadcastProxyChanges()
        {
            InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
            LogManager.Info("Proxy changes broadcasted");
        }

        /// <summary>
        /// Gets current WinHTTP proxy configuration using netsh.
        /// </summary>
        private static string GetWinHttpProxy()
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
                LogManager.Info($"Error reading WinHTTP proxy: {ex.Message}");
            }

            return string.Empty;
        }

        /// <summary>
        /// Sets WinHTTP proxy configuration using netsh.
        /// </summary>
        private static void SetWinHttpProxy(string proxyConfig)
        {
            try
            {
                // Parse the config to determine if it's direct or proxy
                if (proxyConfig.Contains("Direct access (no proxy server)"))
                {
                    LogManager.Info("Restoring WinHTTP to direct access");
                    ExecuteNetsh("winhttp reset proxy");
                }
                else if (proxyConfig.Contains("Proxy Server(s)"))
                {
                    // Extract proxy address from the captured output
                    // Format is typically: "Proxy Server(s) :  http=127.0.0.1:8888;https=127.0.0.1:8888"
                    var lines = proxyConfig.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var line in lines)
                    {
                        if (line.Contains("Proxy Server(s)") && line.Contains(":"))
                        {
                            var proxyPart = line.Substring(line.IndexOf(':') + 1).Trim();

                            // Extract just the address (e.g., "127.0.0.1:8888")
                            string proxyAddress = proxyPart;
                            if (proxyPart.Contains("="))
                            {
                                // If it's "http=127.0.0.1:8888", extract just the address
                                var parts = proxyPart.Split(';')[0].Split('=');
                                if (parts.Length > 1)
                                    proxyAddress = parts[1].Trim();
                            }

                            LogManager.Info($"Restoring WinHTTP proxy to: {proxyAddress}");
                            ExecuteNetsh($"winhttp set proxy {proxyAddress}");
                            return;
                        }
                    }

                    // Fallback: reset if we couldn't parse
                    LogManager.Info("Could not parse proxy config, resetting WinHTTP");
                    ExecuteNetsh("winhttp reset proxy");
                }
                else
                {
                    // Import from IE settings as fallback
                    LogManager.Info("Restoring WinHTTP to import IE settings");
                    ExecuteNetsh("winhttp import proxy source=ie");
                }
            }
            catch (Exception ex)
            {
                LogManager.Info($"Error setting WinHTTP proxy: {ex.Message}");
            }
        }

        private static void ExecuteNetsh(string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                Verb = "runas"
            };

            using var process = Process.Start(psi);
            process?.WaitForExit();
        }
    }
}