using System.Runtime.CompilerServices;

namespace TradosAIMonitor.Tests
{
    internal static class NoLogging
    {
        // Without this the tests write to the application's own log on the computer they run on
        [ModuleInitializer]
        internal static void TurnOff()
        {
            NLog.LogManager.SuspendLogging();
        }
    }
}
