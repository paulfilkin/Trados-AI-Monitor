using System;
using System.Configuration;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using Microsoft.Win32;
using TradosAIMonitor.Services;

namespace TradosAIMonitor
{
    public class NullableDoubleConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value == null)
                return string.Empty;

            if (value is double d)
                return d.ToString("F3", culture);

            return string.Empty;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is string str)
            {
                str = str.Trim();
                if (string.IsNullOrEmpty(str) || str == "-")
                    return null;

                if (double.TryParse(str, NumberStyles.Any, culture, out double result))
                    return result;
            }

            return null;
        }
    }

    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private HeartbeatService? _heartbeatService;
        private Process? _watchdogProcess;
        private string? _snapshotFilePath;
        private string? _heartbeatFilePath;

        public App()
        {
            // Register for unhandled exception events to ensure cleanup
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            // Register for process exit (catches Task Manager kills, shutdowns, etc.)
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        }

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            LogManager.Info("=== APPLICATION STARTING ===");
            LogManager.Info($"Version: {System.Reflection.Assembly.GetExecutingAssembly().GetName().Version}");
            LogManager.Info($"OS: {Environment.OSVersion}");
            LogManager.Info($".NET: {Environment.Version}");

            // CRITICAL: Clear any orphaned proxy from previous crash FIRST
            CleanupOrphanedProxy();

            // THEN take proxy snapshot and launch watchdog
            InitialiseProxyProtection();

            // Initialize language FIRST before any UI is shown
            LanguageManager.Initialize();
            LogManager.Info("Language manager initialised");

            // Set shutdown mode to explicit - don't shutdown when windows close
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Check if a license exists
            var existingLicense = LicenseValidator.LoadLicense();

            if (existingLicense == null)
            {
                LogManager.Info("No existing license found - showing license window");
                // No license found - show license window
                ShowLicenseWindow();
            }
            else
            {
                LogManager.Info("Existing license found - validating");
                // Validate existing license
                var (isValid, email, errorMessage) = LicenseValidator.ValidateLicense(existingLicense);

                if (isValid)
                {
                    LogManager.Info($"License valid for: {email}");
                    // Valid license - start main application
                    StartMainWindow();
                }
                else
                {
                    LogManager.Warn($"Stored license invalid: {errorMessage}");
                    // Invalid license - show license window
                    MessageBox.Show(
                        string.Format(TradosAIMonitor.Resources.Strings.License_InvalidStored, errorMessage),
                        TradosAIMonitor.Resources.Strings.License_InvalidTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    ShowLicenseWindow();
                }
            }
        }

        private void InitialiseProxyProtection()
        {
            try
            {
                LogManager.Info("Initialising proxy protection system");

                // Setup file paths in temp directory
                var tempPath = Path.GetTempPath();
                var sessionId = Guid.NewGuid().ToString("N").Substring(0, 8);
                _snapshotFilePath = Path.Combine(tempPath, $"TradosProxy_Snapshot_{sessionId}.json");
                _heartbeatFilePath = Path.Combine(tempPath, $"TradosProxy_Heartbeat_{sessionId}.txt");

                // Take snapshot of current proxy state
                LogManager.Info("Taking proxy snapshot");
                var snapshot = ProxySnapshot.TakeSnapshot();
                ProxySnapshot.SaveSnapshot(snapshot, _snapshotFilePath);
                LogManager.Info($"Snapshot saved: {_snapshotFilePath}");

                // Start heartbeat service
                LogManager.Info("Starting heartbeat service");
                _heartbeatService = new HeartbeatService(_heartbeatFilePath, updateIntervalMs: 2000);
                _heartbeatService.Start();

                // Launch watchdog process
                LogManager.Info("Launching watchdog process");
                LaunchWatchdog();

                LogManager.Info("Proxy protection system initialised successfully");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error initialising proxy protection");
                // Don't crash the app, but log it
            }
        }

        private void LaunchWatchdog()
        {
            try
            {
                var watchdogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Watchdog.exe");

                if (!File.Exists(watchdogPath))
                {
                    LogManager.Warn($"Watchdog not found: {watchdogPath}");
                    return;
                }

                var currentPid = Process.GetCurrentProcess().Id;
                var arguments = $"--parent {currentPid} --snapshot \"{_snapshotFilePath}\" --heartbeat \"{_heartbeatFilePath}\" --timeout 8000";

                LogManager.Info($"Launching watchdog: {watchdogPath}");
                LogManager.Debug($"Watchdog arguments: {arguments}");

                _watchdogProcess = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = watchdogPath,
                        Arguments = arguments,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    }
                };

                _watchdogProcess.Start();
                LogManager.Info($"Watchdog launched successfully (PID: {_watchdogProcess.Id})");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error launching watchdog");
            }
        }

        private void Application_Exit(object sender, ExitEventArgs e)
        {
            LogManager.Info($"Application exiting with code: {e.ApplicationExitCode}");
            CleanupProxyProtection("Application_Exit");
            LogManager.Shutdown();
        }

        private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            {
                // Don't cleanup here - let watchdog handle crash recovery
                // Just log it
                var ex = e.ExceptionObject as Exception;

                if (ex != null)
                    LogManager.Fatal(ex, "UNHANDLED EXCEPTION - Application will terminate");
                else
                    LogManager.Fatal("UNHANDLED EXCEPTION - Application will terminate (no exception details)");

                if (e.IsTerminating)
                {
                    MessageBox.Show(
                        $"A critical error occurred:\n\n{ex?.Message}\n\nThe application will now close.\n\nYour proxy settings will be restored automatically.",
                        "Critical Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }

        private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            LogManager.Error(e.Exception, "DISPATCHER EXCEPTION");

            MessageBox.Show(
                $"An error occurred:\n\n{e.Exception.Message}\n\nYour proxy settings will be restored automatically.",
                "Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            // Mark as handled to prevent crash
            e.Handled = true;
        }

        private void OnProcessExit(object? sender, EventArgs e)
        {
            LogManager.Info("Process exit event triggered");
            CleanupProxyProtection("Process exit");
        }

        private void CleanupProxyProtection(string source)
        {
            try
            {
                LogManager.Info($"Cleaning up proxy protection: {source}");

                // Stop heartbeat service
                if (_heartbeatService != null)
                {
                    LogManager.Info("Stopping heartbeat service");
                    _heartbeatService.Stop();
                    _heartbeatService.Dispose();
                    _heartbeatService = null;
                }

                // Restore proxy from snapshot
                if (!string.IsNullOrEmpty(_snapshotFilePath) && File.Exists(_snapshotFilePath))
                {
                    LogManager.Info("Restoring proxy from snapshot");
                    if (ProxySnapshot.RestoreSnapshot(_snapshotFilePath))
                        LogonCleanup.Remove();

                    // Clean up snapshot file
                    try
                    {
                        File.Delete(_snapshotFilePath);
                        LogManager.Debug("Snapshot file deleted");
                    }
                    catch (Exception ex)
                    {
                        LogManager.Warn($"Failed to delete snapshot file: {ex.Message}");
                    }
                }

                // Signal watchdog to exit (it will see heartbeat stopped)
                // No need to kill it forcefully - it will exit on its own

                // Clean up heartbeat file
                if (!string.IsNullOrEmpty(_heartbeatFilePath) && File.Exists(_heartbeatFilePath))
                {
                    try
                    {
                        File.Delete(_heartbeatFilePath);
                        LogManager.Debug("Heartbeat file deleted");
                    }
                    catch (Exception ex)
                    {
                        LogManager.Warn($"Failed to delete heartbeat file: {ex.Message}");
                    }
                }

                LogManager.Info($"Proxy protection cleanup successful: {source}");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, $"Proxy protection cleanup failed ({source})");
                // Don't throw - we're in cleanup
            }
        }

        /// <summary>
        /// Clears orphaned proxy from previous crash, but ONLY if it's our proxy (127.0.0.1:8888).
        /// This ensures we don't clear legitimate corporate proxies.
        /// </summary>
        private static void CleanupOrphanedProxy()
        {
            try
            {
                LogManager.Info("Checking for orphaned proxy from previous crash");

                bool foundOrphanedProxy = false;

                // Check registry
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
                    true);

                if (key != null)
                {
                    var proxyEnable = (int)(key.GetValue("ProxyEnable") ?? 0);
                    var proxyServer = (string)(key.GetValue("ProxyServer") ?? "");

                    LogManager.Debug($"Current registry proxy state: Enable={proxyEnable}, Server={proxyServer}");

                    // Clear if ProxyServer contains our proxy
                    if (!string.IsNullOrEmpty(proxyServer) && proxyServer.Contains("127.0.0.1:8888"))
                    {
                        LogManager.Warn("Found orphaned proxy in registry - clearing it");
                        key.SetValue("ProxyEnable", 0);
                        key.SetValue("ProxyServer", "");
                        foundOrphanedProxy = true;
                    }
                }

                // Check WinHTTP separately
                var winHttpProxy = GetWinHttpProxyStatus();
                LogManager.Debug($"Current WinHTTP proxy: {winHttpProxy}");

                if (winHttpProxy.Contains("127.0.0.1:8888"))
                {
                    LogManager.Warn("Found orphaned proxy in WinHTTP - clearing it");
                    foundOrphanedProxy = true;
                }

                // Clear WinHTTP if any orphaned proxy was found
                if (foundOrphanedProxy)
                {
                    LogManager.Info("Resetting WinHTTP proxy");
                    var processInfo = new ProcessStartInfo
                    {
                        FileName = "netsh",
                        Arguments = "winhttp reset proxy",
                        UseShellExecute = true,
                        CreateNoWindow = true,
                        Verb = "runas"
                    };
                    using var process = Process.Start(processInfo);
                    process?.WaitForExit();

                    ProxySnapshot.BroadcastProxyChanges();
                    LogManager.Info("Orphaned proxy cleared successfully");
                }
                else
                {
                    LogManager.Info("No orphaned proxy found");
                }
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error checking for orphaned proxy");
            }
        }

        private static string GetWinHttpProxyStatus()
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

            return string.Empty;
        }

        private void ShowLicenseWindow()
        {
            LogManager.Info("Showing license window");
            var licenseWindow = new LicenseWindow();
            licenseWindow.ShowDialog();

            if (licenseWindow.LicenseActivated)
            {
                LogManager.Info("License activated successfully from license window");
                // License activated successfully
                // Use Dispatcher to ensure we're not blocking the UI thread
                Dispatcher.BeginInvoke(new System.Action(() =>
                {
                    StartMainWindow();
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
            else
            {
                LogManager.Info("User cancelled license activation - application will exit");
                // User cancelled or failed to activate - exit
                Shutdown();
            }
        }

        private void StartMainWindow()
        {
            LogManager.Info("Starting main window");

            try
            {
                // Now that we're starting the main window, switch to normal shutdown mode
                LogManager.Debug("Setting ShutdownMode to OnMainWindowClose");
                ShutdownMode = ShutdownMode.OnMainWindowClose;

                LogManager.Debug("Creating MainWindow instance");
                var mainWindow = new MainWindow();

                LogManager.Debug("Setting as Application.MainWindow");
                MainWindow = mainWindow;

                LogManager.Debug("Calling Show() on MainWindow");
                mainWindow.Show();

                LogManager.Info("Main window started successfully");
            }
            catch (Exception ex)
            {
                LogManager.Fatal(ex, "Failed to start main window");
                MessageBox.Show($"Error starting main window:\n\n{ex.Message}\n\n{ex.StackTrace}", "Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }
    }
}