using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class AnthropicUsageTests
    {
        private const string Request = "{\"model\":\"claude-opus-5-6\",\"system\":\"Translate\",\"messages\":[{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"Hello\"}]}]}";

        private static TokenUsage? Read(string response) => ChatCompletion.Read(Request, response, CallFormat.Messages).Usage;

        private static string Event(string json) => "event: x\ndata: " + json + "\n\n";

        [Fact]
        public void The_prompt_tokens_include_those_read_from_the_cache_and_written_to_it()
        {
            const string response = """
                {"type":"message","model":"claude-opus-5-6","usage":{"input_tokens":100,"cache_read_input_tokens":2000,"cache_creation_input_tokens":300,
                "cache_creation":{"ephemeral_5m_input_tokens":300,"ephemeral_1h_input_tokens":0},"output_tokens":50,"output_tokens_details":{"thinking_tokens":20},
                "server_tool_use":null,"service_tier":"standard","speed":"standard","inference_geo":"global"}}
                """;

            Assert.Equal(
                new ChatCompletion("claude-opus-5-6", "Hello", new TokenUsage(2400, 2000, 50, 2450, 300, "standard")),
                ChatCompletion.Read(Request, response, CallFormat.Messages));
        }

        [Fact]
        public void The_usage_of_a_streamed_response_comes_from_its_first_and_last_events()
        {
            var response = Event("""{"type":"message_start","message":{"usage":{"input_tokens":25,"cache_read_input_tokens":10,"output_tokens":1,"service_tier":"standard"}}}""")
                + Event("""{"type":"ping"}""")
                + Event("""{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hi"}}""")
                + Event("""{"type":"message_delta","delta":{},"usage":{"output_tokens":7}}""")
                + Event("""{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":15,"cache_read_input_tokens":null}}""")
                + Event("""{"type":"message_stop"}""");

            Assert.Equal(new TokenUsage(35, 10, 15, 50, 0, "standard"), Read(response));
        }

        [Fact]
        public void Later_input_counts_replace_the_first_ones()
        {
            var response = Event("""{"type":"message_start","message":{"usage":{"input_tokens":25,"output_tokens":1}}}""")
                + Event("""{"type":"message_delta","delta":{},"usage":{"input_tokens":400,"output_tokens":15}}""");

            Assert.Equal(new TokenUsage(400, 0, 15, 415), Read(response));
        }

        [Fact]
        public void A_stream_that_ended_early_has_no_usage()
        {
            Assert.Null(Read(Event("""{"type":"message_start","message":{"usage":{"input_tokens":25,"output_tokens":1}}}""")
                + Event("""{"type":"error","error":{"type":"overloaded_error"}}""")));
        }

        [Fact]
        public void A_refused_call_used_nothing()
        {
            Assert.Equal(new TokenUsage(0, 0, 0, 0), Read("""{"type":"error","error":{"type":"authentication_error","message":"No"}}"""));
        }

        [Theory]
        [InlineData("\"service_tier\":\"standard\"", "standard")]
        [InlineData("\"service_tier\":null", null)]
        [InlineData("\"service_tier\":\"priority\"", "priority")]
        [InlineData("\"service_tier\":\"batch\"", "batch")]
        [InlineData("\"service_tier\":\"standard\",\"speed\":\"fast\"", "fast-mode")]
        [InlineData("\"service_tier\":\"standard\",\"inference_geo\":\"us\"", "us-only")]
        [InlineData("\"service_tier\":\"standard\",\"inference_geo\":\"not_available\"", "standard")]
        [InlineData("\"cache_creation\":{\"ephemeral_1h_input_tokens\":5}", "1h-cache")]
        [InlineData("\"server_tool_use\":{\"web_search_requests\":1}", "web-search")]
        [InlineData("\"speed\":\"fast\",\"inference_geo\":\"us\"", "fast-mode+us-only")]
        public void Whatever_changes_the_price_is_named(string fields, string? expected)
        {
            Assert.Equal(expected, Read("{\"usage\":{\"input_tokens\":1,\"output_tokens\":1," + fields + "}}")!.ServiceTier);
        }

        [Fact]
        public void The_OpenAI_format_is_read_as_it_is_for_OpenAI()
        {
            const string usage = """{"usage":{"prompt_tokens":20,"completion_tokens":5,"total_tokens":25,"prompt_tokens_details":null},"service_tier":null}""";
            var format = Provider.Anthropic.FormatOf("/v1/chat/completions")!.Value;

            Assert.All(new[] { usage, Event(usage) + "data: [DONE]" }, response =>
                Assert.Equal(new TokenUsage(20, 0, 5, 25), ChatCompletion.Read(Request, response, format).Usage));
        }
    }
}
