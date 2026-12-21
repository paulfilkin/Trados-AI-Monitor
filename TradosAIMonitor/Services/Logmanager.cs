using NLog;
using System;
using System.IO;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Centralised logging manager using NLog.
    /// Provides static access to logging throughout the application.
    /// </summary>
    public static class LogManager
    {
        private static readonly Logger Logger = NLog.LogManager.GetCurrentClassLogger();

        static LogManager()
        {
            // Ensure log directory exists
            var logDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TradosAIMonitor",
                "logs");

            if (!Directory.Exists(logDirectory))
            {
                Directory.CreateDirectory(logDirectory);
            }
        }

        public static void Debug(string message)
        {
            Logger.Debug(message);
        }

        public static void Info(string message)
        {
            Logger.Info(message);
        }

        public static void Warn(string message)
        {
            Logger.Warn(message);
        }

        public static void Error(string message)
        {
            Logger.Error(message);
        }

        public static void Error(Exception ex, string message)
        {
            Logger.Error(ex, message);
        }

        public static void Fatal(string message)
        {
            Logger.Fatal(message);
        }

        public static void Fatal(Exception ex, string message)
        {
            Logger.Fatal(ex, message);
        }

        public static void Shutdown()
        {
            NLog.LogManager.Shutdown();
        }
    }
}