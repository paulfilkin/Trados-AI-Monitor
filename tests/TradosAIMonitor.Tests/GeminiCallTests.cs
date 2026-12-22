using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class GeminiCallTests
    {
        private const string Request = """{"model":"models/gemini-2.5-pro","messages":[{"role":"system","content":"Translate"}]}""";
        private const string Usage = "\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":20,\"total_tokens\":420,\"prompt_tokens_details\":{\"cached_tokens\":40}}";

        private static ChatCompletion Read(string response) => ChatCompletion.Read(Request, response, CallFormat.GoogleChatCompletions);

        [Fact]
        public void A_call_recorded_from_Trados_Studio_is_read()
        {
            Assert.Equal(
                new ChatCompletion("gemini-3.8-flash", "Translate", new TokenUsage(611, 0, 1614, 2225)),
                ChatCompletion.Read(Request.Replace("2.5-pro", "3.8-flash"), """{"model":"models/gemini-3.8-flash","usage":{"completion_tokens":64,"prompt_tokens":611,"total_tokens":2225}}""", CallFormat.GoogleChatCompletions));
        }

        [Fact]
        public void Thinking_tokens_that_are_only_in_the_total_count_as_output()
        {
            Assert.Equal(new TokenUsage(100, 40, 320, 420, 0, "flex"), Read("{\"service_tier\":\"flex\"," + Usage + "}").Usage);
        }

        [Fact]
        public void Thinking_tokens_that_are_in_the_completion_tokens_are_counted_once()
        {
            Assert.Equal(new TokenUsage(100, 0, 320, 420), Read("""{"usage":{"prompt_tokens":100,"completion_tokens":320,"total_tokens":420,"completion_tokens_details":{"reasoning_tokens":300}}}""").Usage);
        }

        [Theory]
        [InlineData("\"gemini-3.8-flash\"", "gemini-3.8-flash")]
        [InlineData("\"models/gemini-3.8-flash\"", "gemini-3.8-flash")]
        [InlineData("\"gemini-2.5-pro-001\"", "gemini-2.5-pro")]
        [InlineData("\"gemini-2.5-pro-lite\"", "gemini-2.5-pro-lite")]
        [InlineData("\"\"", "gemini-2.5-pro")]
        [InlineData("null", "gemini-2.5-pro")]
        public void The_model_is_the_one_that_answered(string answered, string expected)
        {
            Assert.Equal(expected, Read("{\"model\":" + answered + "," + Usage + "}").Model);
        }

        [Fact]
        public void A_streamed_response_is_read()
        {
            var response = "data: {\"model\":\"gemini-3.8-flash\",\"choices\":[]}\n\ndata: {\"model\":\"gemini-3.8-flash\"," + Usage + "}\n\ndata: [DONE]\n\n";

            Assert.Equal(new ChatCompletion("gemini-3.8-flash", "Translate", new TokenUsage(100, 40, 320, 420)), Read(response));
        }

        [Fact]
        public void A_refused_call_used_nothing()
        {
            Assert.Equal(
                new ChatCompletion("gemini-2.5-pro", "Translate", new TokenUsage(0, 0, 0, 0)),
                Read("""[{"error":{"code":404,"status":"NOT_FOUND"}}]"""));
        }

        [Fact]
        public void Other_providers_keep_the_model_of_the_request()
        {
            Assert.Equal("models/gemini-2.5-pro", ChatCompletion.Read(Request, "{\"model\":\"other\"," + Usage + "}").Model);
        }
    }
}
