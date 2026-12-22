using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ProviderTests
    {
        [Theory]
        [InlineData("api.openai.com", "openai")]
        [InlineData("API.OpenAI.com", "openai")]
        [InlineData("api.openai.com.example.net", null)]
        [InlineData("notapi.openai.com", null)]
        [InlineData("openai.com", null)]
        [InlineData("", null)]
        public void Only_the_exact_host_belongs_to_a_provider(string hostname, string? expected)
        {
            Assert.Equal(expected, Provider.ForHost(hostname)?.Id);
        }

        [Theory]
        [InlineData("/v1/chat/completions", true)]
        [InlineData("/v1/models", false)]
        public void Only_calls_that_use_tokens_are_recorded(string path, bool expected)
        {
            Assert.Equal(expected, Provider.OpenAI.IsCall(path));
        }
    }
}
