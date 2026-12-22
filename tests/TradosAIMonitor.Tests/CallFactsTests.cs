using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class CallFactsTests
    {
        [Theory]
        [InlineData("""{"usage":{"prompt_tokens":10,"completion_tokens":50,"total_tokens":60,"completion_tokens_details":{"reasoning_tokens":40}}}""", 40)]
        [InlineData("""{"usage":{"prompt_tokens":10,"completion_tokens":50,"total_tokens":60,"completion_tokens_details":{"reasoning_tokens":0}}}""", 0)]
        [InlineData("""{"usage":{"input_tokens":10,"output_tokens":50,"output_tokens_details":{"thinking_tokens":30}}}""", 30)]
        [InlineData("""{"usage":{"prompt_tokens":611,"completion_tokens":64,"total_tokens":2225}}""", 1550)]
        [InlineData("""{"usage":{"prompt_tokens":10,"completion_tokens":50,"total_tokens":60,"completion_tokens_details":null}}""", null)]
        [InlineData("""{"usage":{"input_tokens":10,"output_tokens":50,"output_tokens_details":{"reasoning_tokens":25},"total_tokens":60}}""", 25)]
        [InlineData("""{"error":{"code":429}}""", null)]
        [InlineData("""[{"error":{"code":429}}]""", null)]
        [InlineData("not JSON", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void Thinking_tokens_are_read_where_they_are_reported(string? response, int? expected)
        {
            Assert.Equal(expected, CallFacts.ThinkingTokensOf(response));
        }

        [Fact]
        public void Thinking_tokens_of_a_streamed_response_are_the_final_ones()
        {
            const string response = """
                data: {"usage":{"completion_tokens_details":{"reasoning_tokens":5}}}

                data: {"usage":{"completion_tokens_details":{"reasoning_tokens":40}}}

                data: [DONE]
                """;

            Assert.Equal(40, CallFacts.ThinkingTokensOf(response));
        }

        [Fact]
        public void Thinking_tokens_are_read_from_the_last_event_of_OpenAIs_Responses()
        {
            const string response = """
                data: {"type":"response.created","response":{"usage":null}}

                data: {"type":"response.completed","response":{"usage":{"output_tokens_details":{"reasoning_tokens":25}}}}
                """;

            Assert.Equal(25, CallFacts.ThinkingTokensOf(response));
        }

        [Theory]
        [InlineData("""{"instructions":"12345","input":"123"}""", "instructions: 5 characters, input: 3 characters")]
        [InlineData("""{"instructions":null,"input":[{"role":"user","content":[{"type":"input_text","text":"1234"}]},{"type":"item_reference"}]}""", "user: 4 characters")]
        [InlineData("""{"messages":[{"role":"system","content":"12345"},{"role":"user","content":[{"type":"text","text":"123"},{"type":"image_url"}]}]}""", "system: 5 characters, user: 3 characters")]
        [InlineData("""{"system":[{"type":"text","text":"1234"}],"messages":[{"role":"user","content":"12"}]}""", "system: 4 characters, user: 2 characters")]
        [InlineData("""{"model":"m"}""", "unknown")]
        [InlineData("not JSON", "unknown")]
        [InlineData(null, "unknown")]
        public void Each_part_of_the_request_has_its_length(string? request, string expected)
        {
            Assert.Equal(expected, CallFacts.RequestPartsOf(request));
        }

        [Theory]
        [InlineData("""{"system":[{"type":"text","text":"a","cache_control":{"type":"ephemeral"}}]}""", "This request asked for it.")]
        [InlineData("""{"messages":[{"role":"user","content":"cache_control"}]}""", "This request did not ask for it.")]
        public void Anthropic_caches_when_the_request_asks_for_it(string request, string expected)
        {
            Assert.EndsWith(expected, CallFacts.CachingRuleOf(Provider.Anthropic.Id, request));
        }

        [Theory]
        [InlineData("openai", "OpenAI caches prompts automatically")]
        [InlineData("gemini", "Google Gemini caches prompts automatically")]
        public void The_others_cache_without_being_asked(string providerId, string expected)
        {
            Assert.StartsWith(expected, CallFacts.CachingRuleOf(providerId, "{}"));
        }
    }
}
