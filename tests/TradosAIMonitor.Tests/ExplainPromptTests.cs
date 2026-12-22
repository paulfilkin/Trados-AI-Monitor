using System.Text.RegularExpressions;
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
                ExplainPrompt.Build("{model} {promptTokens} ${inputRate} ${cachedRate}", Call(tier: tier), new TokenRates(5, 0.0025, null, 9)));
        }

        [Fact]
        public void Cache_writes_and_the_tier_are_added_when_the_call_has_them()
        {
            var prompt = ExplainPrompt.Build("{model}", Call(70, "flex"), new TokenRates(5, 1, 6.25, 9));

            Assert.Contains("70 were written to the cache", prompt);
            Assert.Contains("6.25", prompt);
            Assert.Contains("'flex'", prompt);
        }

        [Fact]
        public void The_default_prompt_has_the_facts_of_the_call()
        {
            var call = new ApiCallData
            {
                ProviderId = Provider.Gemini.Id, Model = "gemini-3.5-flash", PromptTokens = 611, CompletionTokens = 1402, TotalTokens = 2013, Cost = 0.0135345,
                FullRequest = @"{""messages"":[{""role"":""system"",""content"":""Translate""},{""role"":""user"",""content"":""Hallo {cost}""}]}",
                FullResponse = @"{""usage"":{""prompt_tokens"":611,""completion_tokens"":74,""total_tokens"":2013}}"
            };

            var prompt = ExplainPrompt.Build(ExplainPrompt.Default, call, new TokenRates(1.5, 0.15, null, 9));

            Assert.Contains("Provider: Google Gemini", prompt);
            Assert.Contains("Completion tokens: 1402, of which thinking tokens: 1328", prompt);
            Assert.Contains("Cost of the call: $0.0135345", prompt);
            Assert.Contains("system: 9 characters, user: 12 characters", prompt);
            Assert.Contains("Google Gemini caches prompts automatically", prompt);
            Assert.DoesNotContain("OpenAI", prompt);
            // The only placeholder left is the one in the text of the call
            Assert.Single(Regex.Matches(prompt, @"\{[a-zA-Z]+\}"));
        }

        [Fact]
        public void A_cost_that_is_not_known_is_not_given_as_zero()
        {
            var call = Call();
            call.Cost = null;

            Assert.Equal("$unknown", ExplainPrompt.Build("${cost}", call, null));
        }
    }
}
