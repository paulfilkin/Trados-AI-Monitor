using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Captures and restores Windows system proxy configuration.
    /// Handles the WinINet settings, which Trados Studio uses. The WinHTTP proxy is never changed; see WinHttpCleanup.
    /// </summary>
    public class ProxySnapshot
    {
        public class ProxyState
        {
            public int ProxyEnable { get; set; }
            public string ProxyServer { get; set; } = string.Empty;
            public string ProxyOverride { get; set; } = string.Empty;
            public string AutoConfigURL { get; set; } = string.Empty;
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
        /// Restores proxy state to registry. Returns false if it could not.
        /// </summary>
        public static bool RestoreState(ProxyState state)
        {
            try
            {
                LogManager.Info($"Restoring proxy state: Enable={state.ProxyEnable}, Server={state.ProxyServer}");

                // Restore WinINet settings
                using var key = Registry.CurrentUser.OpenSubKey(REGISTRY_PATH, true);
                if (key == null)
                {
                    LogManager.Error("Error restoring proxy state: the Internet Settings registry key was not found");
                    return false;
                }

                key.SetValue("ProxyEnable", state.ProxyEnable);
                key.SetValue("ProxyServer", state.ProxyServer);
                key.SetValue("ProxyOverride", state.ProxyOverride);
                key.SetValue("AutoConfigURL", state.AutoConfigURL);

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
    }
}