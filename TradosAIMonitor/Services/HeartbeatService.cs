using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Maintains a heartbeat file that the watchdog monitors.
    /// Updates timestamp every 2 seconds to prove the app is alive.
    /// </summary>
    public class HeartbeatService : IDisposable
    {
        private readonly string _heartbeatFilePath;
        private readonly Timer _heartbeatTimer;
        private readonly int _updateIntervalMs;
        private bool _disposed;

        public bool IsRunning { get; private set; }

        /// <summary>
        /// Creates a new heartbeat service.
        /// </summary>
        /// <param name="heartbeatFilePath">Path to the heartbeat file</param>
        /// <param name="updateIntervalMs">Update interval in milliseconds (default 2000)</param>
        public HeartbeatService(string heartbeatFilePath, int updateIntervalMs = 2000)
        {
            _heartbeatFilePath = heartbeatFilePath;
            _updateIntervalMs = updateIntervalMs;
            _heartbeatTimer = new Timer(HeartbeatCallback, null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>
        /// Starts the heartbeat service.
        /// </summary>
        public void Start()
        {
            if (IsRunning)
                return;

            LogManager.Info($"Starting heartbeat service: {_heartbeatFilePath}");

            // Write initial heartbeat
            UpdateHeartbeat();

            // Start timer
            _heartbeatTimer.Change(0, _updateIntervalMs);
            IsRunning = true;

            LogManager.Info($"Heartbeat service started (interval: {_updateIntervalMs}ms)");
        }

        /// <summary>
        /// Stops the heartbeat service.
        /// </summary>
        public void Stop()
        {
            if (!IsRunning)
                return;

            LogManager.Info("Stopping heartbeat service");

            _heartbeatTimer.Change(Timeout.Infinite, Timeout.Infinite);
            IsRunning = false;

            // Clean up heartbeat file
            try
            {
                if (File.Exists(_heartbeatFilePath))
                {
                    File.Delete(_heartbeatFilePath);
                    LogManager.Info("Heartbeat file deleted");
                }
            }
            catch (Exception ex)
            {
                LogManager.Info($"Error deleting heartbeat file: {ex.Message}");
            }

            LogManager.Info("Heartbeat service stopped");
        }

        private void HeartbeatCallback(object? state)
        {
            try
            {
                UpdateHeartbeat();
            }
            catch (Exception ex)
            {
                LogManager.Info($"Error updating heartbeat: {ex.Message}");
            }
        }

        private void UpdateHeartbeat()
        {
            try
            {
                // Write current timestamp to file
                var timestamp = DateTime.UtcNow.ToString("O"); // ISO 8601 format
                File.WriteAllText(_heartbeatFilePath, timestamp);
            }
            catch (Exception ex)
            {
                LogManager.Info($"Error writing heartbeat: {ex.Message}");
                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            Stop();
            _heartbeatTimer?.Dispose();
            _disposed = true;
        }
    }
}