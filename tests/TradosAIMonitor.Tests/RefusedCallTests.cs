using System.Linq;
using TradosAIMonitor.Data;
using TradosAIMonitor.Proxy;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class RefusedCallTests
    {
        private const string Request = """{"model":"some-model","messages":[{"role":"system","content":"Translate"}]}""";
        private const string OpenAIError = """{"error":{"message":"You exceeded your quota","type":"insufficient_quota","param":null,"code":"insufficient_quota"}}""";
        private const string AnthropicError = """{"type":"error","error":{"type":"rate_limit_error","message":"Too many requests"}}""";
        private const string GoogleError = """[{"error":{"code":429,"message":"Quota exceeded","status":"RESOURCE_EXHAUSTED"}}]""";

        private static ApiCallData ReadAndStore(DatabaseManager database, Provider provider, CallFormat format, string response, int status, string request = Request)
        {
            var call = TradosProxyServer.ReadCall(new PricingManager(database), provider, format, request, response, status)!;
            database.LogApiCall(call);
            return call;
        }

        [Theory]
        [InlineData("openai", CallFormat.ChatCompletions, OpenAIError, 429, "You exceeded your quota")]
        [InlineData("openai", CallFormat.Responses, OpenAIError, 429, "You exceeded your quota")]
        [InlineData("anthropic", CallFormat.Messages, AnthropicError, 529, "Too many requests")]
        [InlineData("gemini", CallFormat.GoogleChatCompletions, GoogleError, 429, "Quota exceeded")]
        // Neither of these is JSON
        [InlineData("openai", CallFormat.ChatCompletions, "<html>Bad gateway</html>", 502, null)]
        [InlineData("anthropic", CallFormat.Messages, "", 503, null)]
        [InlineData("openai", CallFormat.Responses, "", 401, null)]
        [InlineData("gemini", CallFormat.GoogleChatCompletions, "", 400, null)]
        public void A_refused_call_is_stored_with_its_status_and_reason(string providerId, CallFormat format, string response, int status, string? reason)
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var id = ReadAndStore(database, Provider.WithId(providerId), format, response, status).Id;

            foreach (var call in new[] { database.GetCallById(id)!, database.GetAllCalls().Single(), database.GetRecentCalls().Single() })
            {
                Assert.Equal((true, status, "some-model", 0, 0.0), (call.IsRefused, call.StatusCode, call.Model, call.TotalTokens, call.Cost));
                Assert.Equal(string.Format(Strings.Main_RefusedStatus, status), call.CostText);
            }
            Assert.Equal(reason, Refusal.ReasonIn(database.GetCallById(id)!.FullResponse));
        }

        [Fact]
        public void An_answered_call_is_not_refused()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var id = ReadAndStore(database, Provider.OpenAI, CallFormat.ChatCompletions, """{"usage":{"prompt_tokens":10,"completion_tokens":5,"total_tokens":15}}""", 200).Id;

            var call = database.GetCallById(id)!;
            Assert.Equal((false, 200, 15), (call.IsRefused, call.StatusCode, call.TotalTokens));
            Assert.Equal(Strings.Main_NoPrice, call.CostText);
        }

        [Theory]
        [InlineData("""{"status":"failed","error":{"code":"server_error","message":"The model failed"},"usage":null}""")]
        [InlineData("event: response.created\ndata: {\"type\":\"response.created\",\"response\":{\"status\":\"in_progress\",\"error\":null}}\n\nevent: response.failed\ndata: {\"type\":\"response.failed\",\"response\":{\"status\":\"failed\",\"error\":{\"code\":\"server_error\",\"message\":\"The model failed\"},\"usage\":null}}\n\n")]
        public void A_response_that_failed_after_it_was_accepted_is_not_a_free_call(string response)
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var id = ReadAndStore(database, Provider.OpenAI, CallFormat.Responses, response, 200).Id;

            var call = database.GetCallById(id)!;
            Assert.Equal((true, null, 0), (call.IsRefused, call.StatusCode, call.TotalTokens));
            Assert.Equal(Strings.Main_Refused, call.CostText);
            Assert.Equal("The model failed", Refusal.ReasonIn(call.FullResponse));
        }

        [Fact]
        public void A_response_that_used_tokens_before_it_failed_keeps_its_usage()
        {
            using var file = new TemporaryDatabase();

            var call = ReadAndStore(file.Open(), Provider.OpenAI, CallFormat.Responses,
                """{"status":"failed","error":{"message":"No"},"usage":{"input_tokens":10,"output_tokens":5,"total_tokens":15}}""", 200);

            Assert.Equal((false, 200, 15), (call.IsRefused, call.StatusCode, call.TotalTokens));
        }

        [Fact]
        public void The_model_of_a_refused_Gemini_call_has_no_prefix()
        {
            using var file = new TemporaryDatabase();

            var call = ReadAndStore(file.Open(), Provider.Gemini, CallFormat.GoogleChatCompletions, GoogleError, 404, Request.Replace("some-model", "models/gemini-2.5-pro"));

            Assert.Equal("gemini-2.5-pro", call.Model);
        }

        [Theory]
        [InlineData("""{"error":"Not allowed"}""", "Not allowed")]
        [InlineData("""{"error":{"type":"overloaded_error","message":""}}""", "overloaded_error")]
        [InlineData("""{"error":{}}""", null)]
        [InlineData("""{"error":null}""", null)]
        [InlineData("[]", null)]
        [InlineData("[1]", null)]
        [InlineData(null, null)]
        public void Other_forms_of_an_error_are_read_without_failing(string? response, string? reason)
        {
            Assert.Equal(reason, Refusal.ReasonIn(response));
        }

        [Fact]
        public void Refused_calls_count_as_calls_but_need_no_price()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            database.LogApiCall(new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "answered", TotalTokens = 10, Cost = 0.5 });
            ReadAndStore(database, Provider.OpenAI, CallFormat.ChatCompletions, OpenAIError, 429);
            ReadAndStore(database, Provider.OpenAI, CallFormat.ChatCompletions, OpenAIError, 404);

            Assert.Equal((3, 10, 0.5, 0, 2), database.GetStatistics());
            Assert.Equal(new CalledModel(Provider.OpenAI.Id, "answered", 1), database.GetCalledModels().Single());
        }

        [Fact]
        public void Refused_calls_in_an_earlier_database_are_marked()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            long Store(string? response, int tokens = 0)
            {
                var call = new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "m", PromptTokens = tokens, TotalTokens = tokens, FullRequest = "request", FullResponse = response };
                database.LogApiCall(call);
                return call.Id;
            }
            var google = Store(GoogleError);
            var openAI = Store(OpenAIError);
            var anthropic = Store(AnthropicError);
            var answered = Store("""{"error":null,"usage":{}}""");
            var charged = Store(OpenAIError, 7);
            var unreadable = Store("not JSON");
            file.Execute("ALTER TABLE ApiCalls DROP COLUMN IsRefused; ALTER TABLE ApiCalls DROP COLUMN StatusCode;");

            // The second start finds nothing left to do
            file.Open();
            database = file.Open();

            (bool, int?) StateOf(long id) => (database.GetCallById(id)!.IsRefused, database.GetCallById(id)!.StatusCode);
            Assert.Equal((true, 429), StateOf(google));
            Assert.Equal((true, null), StateOf(openAI));
            Assert.Equal((true, null), StateOf(anthropic));
            Assert.All(new[] { answered, charged, unreadable }, id => Assert.Equal((false, null), StateOf(id)));
            Assert.Equal(Strings.Main_Refused, database.GetCallById(openAI)!.CostText);
            Assert.Equal(6, database.GetAllCalls().Count(call => call.FullRequest == "request"));
        }
    }
}
