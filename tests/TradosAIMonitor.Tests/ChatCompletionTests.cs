using System.Text.Json;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ChatCompletionTests
    {
        private const string Request = "{\"model\":\"gpt-5.5\",\"messages\":[{\"role\":\"system\",\"content\":\"Translate\"}]}";
        private const string Usage = "\"usage\":{\"prompt_tokens\":150,\"completion_tokens\":75,\"total_tokens\":225,\"prompt_tokens_details\":{\"cached_tokens\":50}}";

        [Fact]
        public void An_ordinary_call_is_read()
        {
            Assert.Equal(
                new ChatCompletion("gpt-5.5", "Translate", new TokenUsage(150, 50, 75, 225)),
                ChatCompletion.Read(Request, "{" + Usage + "}"));
        }

        [Fact]
        public void The_tier_comes_from_the_response_and_the_cache_writes_from_the_usage()
        {
            var request = Request.Replace("{\"model\"", "{\"service_tier\":\"priority\",\"model\"");
            var usage = Usage.Replace("\"cached_tokens\":50", "\"cached_tokens\":50,\"cache_write_tokens\":70");
            var expected = new TokenUsage(150, 50, 75, 225, 70, "default");

            Assert.Equal(expected, ChatCompletion.Read(request, "{\"service_tier\":\"default\"," + usage + "}").Usage);
            Assert.Equal(expected, ChatCompletion.Read(request, "data: {\"service_tier\":\"default\"," + usage + "}\n\ndata: [DONE]\n\n").Usage);
            Assert.Equal(expected with { ServiceTier = null }, ChatCompletion.Read(request, "{\"service_tier\":null," + usage + "}").Usage);
        }

        [Fact]
        public void Content_can_be_a_list_of_parts()
        {
            var request = "{\"model\":\"gpt-5.5\",\"messages\":[{\"content\":[{\"type\":\"text\",\"text\":\"One\"},{\"type\":\"image_url\",\"image_url\":{}},{\"type\":\"text\",\"text\":\"two\"}]}]}";

            Assert.Equal("One two", ChatCompletion.Read(request, "{" + Usage + "}").RequestSummary);
        }

        [Theory]
        [InlineData("\n")]
        [InlineData("\r\n")]
        public void The_usage_of_a_streamed_response_is_read(string newLine)
        {
            var response = string.Join(newLine + newLine,
                "data: {\"choices\":[{\"delta\":{\"content\":\"Hi\"}}],\"usage\":null}",
                "data: {\"choices\":[]," + Usage + "}",
                "data: [DONE]",
                "");

            Assert.Equal(new TokenUsage(150, 50, 75, 225), ChatCompletion.Read(Request, response).Usage);
        }

        [Fact]
        public void A_streamed_response_that_does_not_report_its_usage_has_none()
        {
            Assert.Null(ChatCompletion.Read(Request, "data: {\"choices\":[]}\n\ndata: [DONE]\n\n").Usage);
        }

        [Fact]
        public void A_refused_call_used_nothing()
        {
            Assert.Equal(new TokenUsage(0, 0, 0, 0), ChatCompletion.Read(Request, "{\"error\":{\"message\":\"No\"}}").Usage);
        }

        [Theory]
        [InlineData("{\"model\":\"m\"}")]
        [InlineData("{\"model\":\"m\",\"messages\":[]}")]
        [InlineData("{\"model\":\"m\",\"messages\":[{\"role\":\"assistant\"}]}")]
        public void A_request_with_no_text_is_still_read(string request)
        {
            Assert.Equal("N/A", ChatCompletion.Read(request, "{" + Usage + "}").RequestSummary);
        }

        [Fact]
        public void A_long_text_is_shortened()
        {
            var request = "{\"model\":\"m\",\"messages\":[{\"content\":\"" + new string('x', 200) + "\"}]}";

            Assert.Equal(new string('x', 100) + "...", ChatCompletion.Read(request, "{}").RequestSummary);
        }

        [Fact]
        public void A_response_that_is_not_json_is_refused()
        {
            Assert.ThrowsAny<JsonException>(() => ChatCompletion.Read(Request, "<html>"));
        }
    }
}
