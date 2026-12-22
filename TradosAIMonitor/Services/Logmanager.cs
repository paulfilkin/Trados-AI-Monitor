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
            Logger.Debug(LogText.WithoutUserName(message));
        }

        public static void Info(string message)
        {
            Logger.Info(LogText.WithoutUserName(message));
        }

        public static void Warn(string message)
        {
            Logger.Warn(LogText.WithoutUserName(message));
        }

        public static void Error(string message)
        {
            Logger.Error(LogText.WithoutUserName(message));
        }

        public static void Error(Exception ex, string message)
        {
            Logger.Error(WithException(ex, message));
        }

        public static void Fatal(string message)
        {
            Logger.Fatal(LogText.WithoutUserName(message));
        }

        public static void Fatal(Exception ex, string message)
        {
            Logger.Fatal(WithException(ex, message));
        }

        // Written as part of the message, because the paths in an exception hold the user's name too
        private static string WithException(Exception ex, string message)
        {
            return LogText.WithoutUserName($"{message}{Environment.NewLine}EXCEPTION: {ex}");
        }

        public static void Shutdown()
        {
            NLog.LogManager.Shutdown();
        }
    }
}