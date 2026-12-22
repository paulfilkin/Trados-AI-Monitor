using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ResponsesUsageTests
    {
        private const string Request = """{"model":"gpt-5.4-mini","instructions":"Translate","input":"Hello"}""";

        private const string Usage = """
            "usage":{"input_tokens":2000,"input_tokens_details":{"cached_tokens":1200,"cache_write_tokens":300},"output_tokens":90,"output_tokens_details":{"reasoning_tokens":64},"total_tokens":2090}
            """;

        private static ChatCompletion Read(string response, string request = Request) => ChatCompletion.Read(request, response, CallFormat.Responses);

        private static string Event(string type, string response) => $"event: {type}\ndata: {{\"type\":\"{type}\",\"response\":{response}}}\n\n";

        [Fact]
        public void A_whole_response_is_read()
        {
            var response = """{"object":"response","status":"completed","model":"gpt-5.4-mini-2026-03-17","service_tier":"flex","output":[{"type":"reasoning"},{"type":"message"}],""" + Usage + "}";

            Assert.Equal(new ChatCompletion("gpt-5.4-mini", "Translate", new TokenUsage(2000, 1200, 90, 2090, 300, "flex")), Read(response));
        }

        [Theory]
        [InlineData("response.completed")]
        [InlineData("response.incomplete")]
        public void The_usage_of_a_streamed_response_comes_from_its_last_event(string last)
        {
            var start = Event("response.created", """{"status":"in_progress","service_tier":"auto","usage":null}""")
                + "event: response.output_text.delta\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"Ciao\"}\n\n";

            Assert.Equal(new TokenUsage(2000, 1200, 90, 2090, 300, "default"), Read(start + Event(last, """{"service_tier":"default",""" + Usage + "}")).Usage);
            // It ended early
            Assert.Null(Read(start).Usage);
        }

        [Theory]
        [InlineData("""{"error":{"message":"No"}}""")]
        [InlineData("""{"status":"failed","error":{"code":"server_error"},"usage":null}""")]
        public void A_call_that_was_refused_or_failed_used_nothing(string response)
        {
            Assert.Equal(new TokenUsage(0, 0, 0, 0), Read(response).Usage);
        }

        [Theory]
        [InlineData("queued")]
        [InlineData("in_progress")]
        public void Work_that_goes_on_in_the_background_has_no_usage_yet(string status)
        {
            Assert.Null(Read("{\"status\":\"" + status + "\",\"usage\":null}").Usage);
        }

        [Theory]
        [InlineData("default", """{"type":"web_search_call"},{"type":"web_search_call"},{"type":"message"}""", 0, "web-search")]
        [InlineData("priority", """{"type":"file_search_call"},{"type":"code_interpreter_call"}""", 0, "priority+file-search+code-interpreter")]
        [InlineData("default", """{"type":"message"}""", 300, "12h-cache")]
        [InlineData("default", """{"type":"function_call"},{"type":"message"}""", 0, "default")]
        public void Whatever_changes_the_price_is_in_the_tier(string tier, string output, int longWrites, string expected)
        {
            var response = $$$"""
                {"service_tier":"{{{tier}}}","output":[{{{output}}}],"usage":{"input_tokens":1000,"input_tokens_details":{"cache_write_tokens":300,"cache_write_tokens_details":{"ttl_12h_tokens":{{{longWrites}}}}},"output_tokens":10,"total_tokens":1010}}
                """;

            var usage = Read(response).Usage!;

            Assert.Equal(expected, usage.ServiceTier);
            // There is a price only where the tier is one with rates of its own
            Assert.Equal(expected == "default", DefaultPricing.Find(Provider.OpenAI.Id, "gpt-5.4-mini")!.RatesFor(usage) != null);
        }

        [Theory]
        [InlineData("""{"model":"m","input":"Hello"}""", "Hello")]
        [InlineData("""{"model":"m","instructions":"","input":[{"role":"user","content":"Hello"}]}""", "Hello")]
        [InlineData("""{"model":"m","instructions":null,"input":[{"role":"developer","content":[{"type":"input_text","text":"One"},{"type":"input_image"},{"type":"input_text","text":"two"}]}]}""", "One two")]
        [InlineData("""{"model":"m","input":[{"type":"item_reference","id":"x"}]}""", "N/A")]
        [InlineData("""{"model":"m"}""", "N/A")]
        public void The_summary_is_the_input_when_there_are_no_instructions(string request, string expected)
        {
            Assert.Equal(expected, Read("{" + Usage + "}", request).RequestSummary);
        }
    }
}
