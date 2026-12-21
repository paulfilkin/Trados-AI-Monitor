using TradosAIMonitor.Watchdog;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ProxyRulesTests
    {
        private static readonly ProxyState CompanyProxy = new() { ProxyEnable = 1, ProxyServer = "proxy.example.com:8080" };

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("proxy.example.com:8080")]
        public void Settings_that_are_not_the_monitors_are_left_alone(string? current)
        {
            Assert.Equal(ProxyAction.LeaveAlone, ProxyRules.Decide(current, CompanyProxy));
        }

        [Fact]
        public void A_company_proxy_survives_a_normal_exit()
        {
            // The application restores the proxy and deletes its snapshot before it ends
            Assert.Equal(ProxyAction.LeaveAlone, ProxyRules.Decide("proxy.example.com:8080", null));
        }

        [Theory]
        [InlineData("127.0.0.1:8888")]
        [InlineData("http=127.0.0.1:8888;https=127.0.0.1:8888")]
        public void The_users_settings_are_restored_after_a_crash(string current)
        {
            Assert.Equal(ProxyAction.RestoreSnapshot, ProxyRules.Decide(current, CompanyProxy));
        }

        [Fact]
        public void Having_had_no_proxy_is_restored_too()
        {
            Assert.Equal(ProxyAction.RestoreSnapshot, ProxyRules.Decide("127.0.0.1:8888", new ProxyState()));
        }

        [Fact]
        public void The_monitors_proxy_is_cleared_when_there_is_no_snapshot()
        {
            Assert.Equal(ProxyAction.Clear, ProxyRules.Decide("127.0.0.1:8888", null));
        }

        [Fact]
        public void A_snapshot_of_the_monitors_own_proxy_is_not_restored()
        {
            var snapshot = new ProxyState { ProxyEnable = 1, ProxyServer = "127.0.0.1:8888" };

            Assert.Equal(ProxyAction.Clear, ProxyRules.Decide("127.0.0.1:8888", snapshot));
        }
    }
}
