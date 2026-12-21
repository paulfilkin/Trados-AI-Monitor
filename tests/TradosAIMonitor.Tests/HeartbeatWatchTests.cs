using TradosAIMonitor.Watchdog;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class HeartbeatWatchTests
    {
        [Fact]
        public void The_heartbeat_is_lost_after_the_limit_of_late_checks_in_a_row()
        {
            var watch = new HeartbeatWatch(3);

            Assert.False(watch.IsLost(heartbeatFresh: false));
            Assert.False(watch.IsLost(heartbeatFresh: false));
            Assert.True(watch.IsLost(heartbeatFresh: false));
        }

        [Fact]
        public void A_fresh_heartbeat_starts_the_count_again()
        {
            var watch = new HeartbeatWatch(3);

            watch.IsLost(heartbeatFresh: false);
            watch.IsLost(heartbeatFresh: false);
            Assert.False(watch.IsLost(heartbeatFresh: true));
            Assert.False(watch.IsLost(heartbeatFresh: false));
            Assert.False(watch.IsLost(heartbeatFresh: false));
            Assert.True(watch.IsLost(heartbeatFresh: false));
        }
    }
}
