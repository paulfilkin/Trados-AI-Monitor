namespace TradosAIMonitor.Watchdog
{
    /// <summary>
    /// Counts late heartbeats, so that one late reading is not taken for a frozen application.
    /// A computer waking from sleep gives a late reading before the application has had time to write again.
    /// </summary>
    internal class HeartbeatWatch
    {
        private readonly int _lateLimit;
        private int _lateInARow;

        public HeartbeatWatch(int lateLimit)
        {
            _lateLimit = lateLimit;
        }

        /// <summary>
        /// Records one check. Returns true once the heartbeat has been late for the whole run of checks.
        /// </summary>
        public bool IsLost(bool heartbeatFresh)
        {
            _lateInARow = heartbeatFresh ? 0 : _lateInARow + 1;
            return _lateInARow >= _lateLimit;
        }
    }
}
