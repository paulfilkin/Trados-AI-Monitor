using System.Net;
using TradosAIMonitor.Proxy;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class TradosProxyServerTests
    {
        [Fact]
        public void The_proxy_listens_on_this_computer_only()
        {
            var endPoint = TradosProxyServer.CreateEndPoint(8888);

            Assert.Equal(IPAddress.Loopback, endPoint.IpAddress);
            Assert.Equal(8888, endPoint.Port);
        }
    }
}
