using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class WinHttpCleanupTests
    {
        [Theory]
        [InlineData("Current WinHTTP proxy settings:\r\n\r\n    Proxy Server(s) :  127.0.0.1:8888\r\n    Bypass List     :  *.adobe.com;<local>\r\n")]
        [InlineData("Proxy Server(s) :  http=127.0.0.1:8888;https=127.0.0.1:8888")]
        [InlineData("Aktuelle WinHTTP-Proxyeinstellungen:\r\n\r\n    Proxyserver:  127.0.0.1:8888\r\n")]
        public void A_proxy_left_by_the_monitor_is_recognised_in_any_language(string netshOutput)
        {
            Assert.True(WinHttpCleanup.IsMonitorProxy(netshOutput));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Current WinHTTP proxy settings:\r\n\r\n    Direct access (no proxy server).\r\n")]
        [InlineData("Proxy Server(s) :  proxy.example.com:8080\r\n    Bypass List     :  <local>\r\n")]
        [InlineData("Proxy Server(s) :  127.0.0.1:3128\r\n")]
        public void Any_other_setting_is_the_users_own(string? netshOutput)
        {
            Assert.False(WinHttpCleanup.IsMonitorProxy(netshOutput));
        }
    }
}
