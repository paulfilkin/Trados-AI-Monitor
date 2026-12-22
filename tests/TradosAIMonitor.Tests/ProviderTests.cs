using System.Linq;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ProviderTests
    {
        [Theory]
        [InlineData("api.openai.com", "openai")]
        [InlineData("API.OpenAI.com", "openai")]
        [InlineData("api.anthropic.com", "anthropic")]
        [InlineData("api.openai.com.example.net", null)]
        [InlineData("generativelanguage.googleapis.com", "gemini")]
        [InlineData("www.googleapis.com", null)]
        [InlineData("platform.anthropic.com", null)]
        [InlineData("notapi.openai.com", null)]
        [InlineData("openai.com", null)]
        [InlineData("", null)]
        public void Only_the_exact_host_belongs_to_a_provider(string hostname, string? expected)
        {
            Assert.Equal(expected, Provider.ForHost(hostname)?.Id);
        }

        [Theory]
        [InlineData("openai", "/v1/chat/completions", CallFormat.ChatCompletions)]
        [InlineData("openai", "/v1/responses", CallFormat.Responses)]
        [InlineData("openai", "/v1/responses/resp_1", null)]
        [InlineData("openai", "/v1/responses/resp_1/cancel", null)]
        [InlineData("openai", "/v1/responses/compact", null)]
        [InlineData("openai", "/v1/responses/input_tokens", null)]
        [InlineData("anthropic", "/v1/responses", null)]
        [InlineData("openai", "/v1/models", null)]
        [InlineData("openai", "/v1/messages", null)]
        [InlineData("anthropic", "/v1/messages", CallFormat.Messages)]
        [InlineData("anthropic", "/v1/messages/", CallFormat.Messages)]
        [InlineData("anthropic", "/v1/chat/completions", CallFormat.ChatCompletions)]
        [InlineData("anthropic", "/v1/messages/count_tokens", null)]
        [InlineData("anthropic", "/v1/messages/batches", null)]
        [InlineData("gemini", "/v1beta/openai/chat/completions", CallFormat.GoogleChatCompletions)]
        [InlineData("gemini", "/v1beta/openai/models", null)]
        [InlineData("gemini", "/v1beta/models/gemini-3.8-flash:generateContent", null)]
        public void Only_calls_that_use_tokens_are_recorded(string providerId, string path, CallFormat? expected)
        {
            Assert.Equal(expected, Provider.All.Single(provider => provider.Id == providerId).FormatOf(path));
        }

        [Theory]
        [InlineData("claude-new", "anthropic")]
        [InlineData("gemini-new", "gemini")]
        [InlineData("gpt-new", "openai")]
        [InlineData("", "openai")]
        public void A_new_model_gets_its_provider_from_its_name(string model, string expected)
        {
            Assert.Equal(expected, Provider.ForModelName(model).Id);
        }
    }
}
