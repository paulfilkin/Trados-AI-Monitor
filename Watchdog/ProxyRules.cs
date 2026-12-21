using System;

namespace TradosAIMonitor.Watchdog
{
    internal enum ProxyAction
    {
        LeaveAlone,
        RestoreSnapshot,
        Clear
    }

    /// <summary>
    /// Decides what to do with the user's proxy settings once the application has gone.
    /// </summary>
    internal static class ProxyRules
    {
        // The application's own address. TradosProxyServer and ProxyCleanup use the same one.
        public const string MonitorAddress = "127.0.0.1:8888";

        public static bool IsMonitorProxy(string? proxyServer)
        {
            return proxyServer != null && proxyServer.Contains(MonitorAddress, StringComparison.Ordinal);
        }

        /// <summary>
        /// The settings are changed only while they still point at the monitor. After a normal exit the
        /// application has already put the user's own settings back, and those must not be touched.
        /// </summary>
        public static ProxyAction Decide(string? currentProxyServer, ProxyState? snapshot)
        {
            if (!IsMonitorProxy(currentProxyServer))
                return ProxyAction.LeaveAlone;

            // A snapshot that points at the monitor would put the dead proxy straight back
            if (snapshot == null || IsMonitorProxy(snapshot.ProxyServer))
                return ProxyAction.Clear;

            return ProxyAction.RestoreSnapshot;
        }
    }
}
