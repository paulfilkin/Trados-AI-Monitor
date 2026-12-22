using System;
using System.ComponentModel;
using System.Diagnostics;
using Titanium.Web.Proxy.EventArguments;
using TradosAIMonitor.Services;

namespace TradosAIMonitor.Proxy
{
    /// <summary>
    /// The program on this computer that made a connection to the proxy.
    /// </summary>
    public static class CallingProgram
    {
        // The name of its process, which is the same in every version
        private const string TradosStudio = "SDLTradosStudio";

        /// <summary>
        /// The name of the process that made a connection, or null if it can't be found.
        /// </summary>
        public static string? NameFor(TunnelConnectSessionEventArgs e)
        {
            try
            {
                return NameOf(e.HttpClient.ProcessId.Value);
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error finding the program that made a connection");
                return null;
            }
        }

        /// <summary>
        /// The name of a process, or null if there is none with that ID.
        /// </summary>
        public static string? NameOf(int processId)
        {
            // The library gives 0 or -1 when it finds no process, and 0 is also Windows' own idle process
            if (processId <= 0)
                return null;

            try
            {
                using var process = Process.GetProcessById(processId);
                return process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // It has ended since it made the connection
                return null;
            }
        }

        public static bool IsTradosStudio(string? name)
        {
            return string.Equals(name, TradosStudio, StringComparison.OrdinalIgnoreCase);
        }
    }
}
