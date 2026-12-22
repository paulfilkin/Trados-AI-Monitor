using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ExplainPromptTests
    {
        private static ApiCallData Call(int cacheWriteTokens = 0, string? tier = null)
        {
            return new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "m", PromptTokens = 100, CacheWriteTokens = cacheWriteTokens, ServiceTier = tier };
        }

        [Theory]
        [InlineData(null)]
        [InlineData("default")]
        public void An_ordinary_call_adds_nothing_to_the_template(string? tier)
        {
            Assert.Equal(
                "m 100 $5.00 $0.0025",
                OpenAIExplainer.BuildPrompt("{model} {promptTokens} ${inputRate} ${cachedRate}", Call(tier: tier), new TokenRates(5, 0.0025, null, 9)));
        }

        [Fact]
        public void Cache_writes_and_the_tier_are_added_when_the_call_has_them()
        {
            var prompt = OpenAIExplainer.BuildPrompt("{model}", Call(70, "flex"), new TokenRates(5, 1, 6.25, 9));

            Assert.Contains("70 were written to the cache", prompt);
            Assert.Contains("6.25", prompt);
            Assert.Contains("'flex'", prompt);
        }
    }
}
