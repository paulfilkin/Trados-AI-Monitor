using System.Net;
using TradosAIMonitor.Proxy;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class TradosProxyServerTests
    {
        [Theory]
        [InlineData("api.openai.com", true)]
        [InlineData("API.OpenAI.com", true)]
        [InlineData("api.openai.com.example.net", false)]
        [InlineData("notapi.openai.com", false)]
        [InlineData("openai.com", false)]
        [InlineData("", false)]
        public void Only_the_exact_host_is_decrypted(string hostname, bool expected)
        {
            Assert.Equal(expected, TradosProxyServer.IsOpenAI(hostname));
        }

        [Fact]
        public void The_proxy_listens_on_this_computer_only()
        {
            var endPoint = TradosProxyServer.CreateEndPoint(8888);

            Assert.Equal(IPAddress.Loopback, endPoint.IpAddress);
            Assert.Equal(8888, endPoint.Port);
        }
    }
}
