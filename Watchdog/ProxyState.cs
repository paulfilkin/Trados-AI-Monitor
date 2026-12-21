using System;

namespace TradosAIMonitor.Watchdog
{
    // Simple proxy state class matching the snapshot format
    internal class ProxyState
    {
        public int ProxyEnable { get; set; }
        public string? ProxyServer { get; set; }
        public string? ProxyOverride { get; set; }
        public string? AutoConfigURL { get; set; }
        public string? WinHttpProxy { get; set; }
        public DateTime CapturedAt { get; set; }
    }
}
