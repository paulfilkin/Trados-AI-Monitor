using System;
using System.Configuration;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;

namespace TradosAIMonitor
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private HeartbeatService? _heartbeatService;
        private Process? _watchdogProcess;
        private string? _snapshotFilePath;
        private string? _heartbeatFilePath;
        private bool _isUninstalling;

        // Held while the application runs, so that the installer and the uninstaller know. TradosAIMonitor.iss has the same name
        private Mutex? _runningMutex;
        private const string RunningMutexName = "TradosAIMonitor_Running";

        /// <summary>
        /// The installer of an update, to start when the application has closed.
        /// </summary>
        public string? InstallerPath { get; set; }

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
            // Before anything that touches the proxy or starts the watchdog
            if (e.Args.Contains(UninstallCleanup.Switch))
            {
                CleanUpForUninstall(e.Args.Contains(UninstallCleanup.SilentSwitch));
                return;
            }

            _runningMutex = new Mutex(false, RunningMutexName);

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

            DeleteSavedLicence();

            if (!WinHttpCleanup.ClearLeftover())
            {
                LocalMessageBox.Show(
                    Strings.App_WinHttpClearError,
                    Strings.App_Title,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            StartMainWindow();
        }

        private void CleanUpForUninstall(bool isSilent)
        {
            _isUninstalling = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            LanguageManager.Initialize();
            try
            {
                UninstallCleanup.Run(isSilent);
            }
            finally
            {
                Shutdown();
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
            // There is no proxy to restore then, and a log written now would stay behind
            if (_isUninstalling)
                return;

            LogManager.Info($"Application exiting with code: {e.ApplicationExitCode}");
            if (CleanupProxyProtection("Application_Exit"))
            {
                if (InstallerPath != null)
                    StartInstaller(InstallerPath);
            }
            else
            {
                LocalMessageBox.Show(
                    Strings.Main_ProxyRestoreError,
                    Strings.App_Title,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            LogManager.Shutdown();
        }

        /// <summary>
        /// Whether the application runs a second time. The installer would then stop without a word.
        /// </summary>
        public bool IsAnotherCopyRunning()
        {
            // The name exists for as long as any copy holds it, so this one lets go of it first
            _runningMutex?.Dispose();
            var isRunning = Mutex.TryOpenExisting(RunningMutexName, out var other);
            other?.Dispose();
            _runningMutex = new Mutex(false, RunningMutexName);
            return isRunning;
        }

        private void StartInstaller(string path)
        {
            try
            {
                // The user's own proxy is back, so the watchdog has nothing left to do. It would end by itself,
                // but only after a few seconds, and the installer can't replace it while it runs
                if (_watchdogProcess is { HasExited: false })
                {
                    _watchdogProcess.Kill();
                    _watchdogProcess.WaitForExit(5000);
                }

                // The installer refuses to run while the application holds this
                _runningMutex?.Dispose();

                LogManager.Info("Starting the installer of the update");
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    // The last one is the application's own, see TradosAIMonitor.iss
                    Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=yes",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error starting the installer");
                LocalMessageBox.Show(
                    string.Format(Strings.Update_ErrorStart, ex.Message),
                    Strings.Update_Title,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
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
                    LocalMessageBox.Show(
                        string.Format(Strings.App_CriticalError, ex?.Message),
                        Strings.App_CriticalErrorTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }

        private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            LogManager.Error(e.Exception, "DISPATCHER EXCEPTION");

            LocalMessageBox.Show(
                string.Format(Strings.App_Error, e.Exception.Message),
                Strings.Common_Error,
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            // Mark as handled to prevent crash
            e.Handled = true;
        }

        private void OnProcessExit(object? sender, EventArgs e)
        {
            // There is no proxy to restore then, and a log written now would stay behind
            if (_isUninstalling)
                return;

            LogManager.Info("Process exit event triggered");
            CleanupProxyProtection("Process exit");
        }

        /// <summary>
        /// Returns false if the user's own proxy settings could not be restored.
        /// </summary>
        private bool CleanupProxyProtection(string source)
        {
            var restored = true;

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
                    restored = ProxySnapshot.RestoreSnapshot(_snapshotFilePath);
                    if (restored)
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

                if (restored)
                    LogManager.Info($"Proxy protection cleanup successful: {source}");
                else
                    LogManager.Error($"Proxy settings could not be restored: {source}");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, $"Proxy protection cleanup failed ({source})");
                // Don't throw - we're in cleanup
            }

            return restored;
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

                    LogManager.Debug($"Current registry proxy state: Enable={proxyEnable}, Server={LogText.IsSet(proxyServer)}");

                    // Clear if ProxyServer contains our proxy
                    if (!string.IsNullOrEmpty(proxyServer) && proxyServer.Contains("127.0.0.1:8888"))
                    {
                        LogManager.Warn("Found orphaned proxy in registry - clearing it");
                        key.SetValue("ProxyEnable", 0);
                        key.SetValue("ProxyServer", "");
                        foundOrphanedProxy = true;
                    }
                }

                if (foundOrphanedProxy)
                {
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

        /// <summary>
        /// Deletes the licence key that versions up to 1.3.2 saved. It contains the user's email address.
        /// </summary>
        private static void DeleteSavedLicence()
        {
            try
            {
                var licencePath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TradosAIMonitor",
                    "license.key");

                if (File.Exists(licencePath))
                {
                    File.Delete(licencePath);
                    LogManager.Info("Saved licence key deleted");
                }
            }
            catch (Exception ex)
            {
                LogManager.Warn($"Failed to delete the saved licence key: {ex.Message}");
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
                _ = mainWindow.CheckForUpdatesAsync();
            }
            catch (Exception ex)
            {
                LogManager.Fatal(ex, "Failed to start main window");
                LocalMessageBox.Show(string.Format(Strings.App_StartError, ex.Message), Strings.App_StartErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }
    }
}