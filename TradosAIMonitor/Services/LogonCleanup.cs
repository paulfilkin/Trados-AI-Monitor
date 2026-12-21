using System;
using System.IO;
using Microsoft.Win32;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Registers ProxyCleanup.exe to run at the next logon while the Windows proxy points at the monitor.
    /// It covers a power cut or a forced shutdown, which end the watchdog as well as the application.
    /// </summary>
    public static class LogonCleanup
    {
        private const string RUN_ONCE_PATH = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
        // Watchdog and ProxyCleanup remove the same value
        private const string VALUE_NAME = "TradosAIMonitor_ClearProxy";

        public static void Register()
        {
            try
            {
                var cleanupPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ProxyCleanup.exe");

                if (!File.Exists(cleanupPath))
                {
                    LogManager.Warn($"ProxyCleanup not found: {cleanupPath}");
                    return;
                }

                using var key = Registry.CurrentUser.CreateSubKey(RUN_ONCE_PATH);
                key.SetValue(VALUE_NAME, $"\"{cleanupPath}\"");
                LogManager.Info("Logon clean-up registered");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error registering the logon clean-up");
            }
        }

        public static void Remove()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RUN_ONCE_PATH, true);
                key?.DeleteValue(VALUE_NAME, false);
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error removing the logon clean-up");
            }
        }
    }
}
