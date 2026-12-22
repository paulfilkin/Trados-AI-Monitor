using System;
using System.Linq;
using System.Threading.Tasks;
using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ExplanationCallTests
    {
        private const string Request = @"{""model"":""gpt-4o"",""messages"":[{""role"":""user"",""content"":""Explain""}]}";
        private const string Response = @"{""service_tier"":""default"",""usage"":{""prompt_tokens"":1000000,""completion_tokens"":100000,""total_tokens"":1100000}}";

        private static ApiCallData Call(bool isExplanation, double? cost)
        {
            return new ApiCallData { ProviderId = Provider.OpenAI.Id, Timestamp = new DateTime(2026, 12, 22), Model = "gpt-4o", Cost = cost, IsExplanation = isExplanation };
        }

        [Fact]
        public void An_explanation_is_read_with_its_tokens_and_its_cost()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            database.SaveOwnPrice(new ModelPrice(Provider.OpenAI.Id, "gpt-4o", 2, null, 10, null, new DateTime(2026, 12, 1), true));

            var call = CallExplainer.ReadCall(database, Provider.OpenAI, Request, Response);

            Assert.True(call.IsExplanation);
            Assert.Equal(("gpt-4o", new TokenUsage(1_000_000, 0, 100_000, 1_100_000, 0, "default")), (call.Model, call.Usage));
            Assert.Equal(3.0, call.Cost!.Value, 6);
            Assert.Equal((Request, Response), (call.FullRequest, call.FullResponse));
        }

        [Fact]
        public void An_explanation_by_a_model_without_a_price_has_no_cost()
        {
            using var file = new TemporaryDatabase();

            Assert.Null(CallExplainer.ReadCall(file.Open(), Provider.OpenAI, Request.Replace("gpt-4o", "no-such-model"), Response).Cost);
        }

        // The prices of gemini-3.5-flash-lite: input 0.3, output 2.5
        [Fact]
        public void An_explanation_has_the_price_of_the_provider_that_wrote_it()
        {
            using var file = new TemporaryDatabase();
            var response = @"{""model"":""models/gemini-3.5-flash-lite"",""usage"":{""prompt_tokens"":1000,""completion_tokens"":100,""total_tokens"":2100}}";

            var call = CallExplainer.ReadCall(file.Open(), Provider.Gemini, Request.Replace("gpt-4o", "gemini-3.5-flash-lite"), response);

            Assert.Equal((Provider.Gemini.Id, "gemini-3.5-flash-lite", 1100), (call.ProviderId, call.Model, call.CompletionTokens));
            Assert.Equal(0.00305, call.Cost!.Value, 8);
        }

        [Theory]
        [InlineData("openai", "https://api.openai.com/v1/chat/completions")]
        [InlineData("anthropic", "https://api.anthropic.com/v1/chat/completions")]
        [InlineData("gemini", "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions")]
        public async Task The_request_goes_to_the_provider_that_was_chosen(string id, string address)
        {
            using var request = CallExplainer.CreateRequest(Provider.WithId(id), "key", "m", "Explain");

            Assert.Equal((address, "Bearer key"), (request.RequestUri!.ToString(), request.Headers.Authorization!.ToString()));
            Assert.Equal(@"{""model"":""m"",""messages"":[{""role"":""user"",""content"":""Explain""}],""max_completion_tokens"":4000}", await request.Content!.ReadAsStringAsync());
        }

        [Fact]
        public void The_model_suggested_for_each_provider_has_a_price()
        {
            Assert.All(Provider.All, provider => Assert.NotNull(DefaultPricing.Find(provider.Id, provider.ExplainModel)));
        }

        [Fact]
        public void The_calls_Explain_made_are_told_from_the_others()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var studio = Call(false, 1);
            var explanation = Call(true, 1);
            database.LogApiCall(studio);
            database.LogApiCall(explanation);

            Assert.False(database.GetCallById(studio.Id)!.IsExplanation);
            Assert.True(database.GetCallById(explanation.Id)!.IsExplanation);
            Assert.Equal(new[] { false, true }, database.GetRecentCalls().Select(call => call.IsExplanation));
            Assert.Equal(new[] { false, true }, database.GetAllCalls().OrderBy(call => call.Id).Select(call => call.IsExplanation));
            Assert.Equal("gpt-4o", studio.ModelText);
            Assert.NotEqual("gpt-4o", explanation.ModelText);
            Assert.Contains("gpt-4o", explanation.ModelText);
        }

        [Fact]
        public void The_totals_include_explanations_and_their_share_is_known()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            Assert.Equal((0, null), database.GetExplanationStatistics());

            database.LogApiCall(Call(true, null));
            Assert.Equal((1, null), database.GetExplanationStatistics());

            database.LogApiCall(Call(true, 0.25));
            database.LogApiCall(Call(false, 2));
            Assert.Equal((2, 0.25), database.GetExplanationStatistics());

            var totals = database.GetStatistics();
            Assert.Equal((3, 2.25, 1), (totals.TotalCalls, totals.TotalCost, totals.CallsWithoutPrice));
        }

        [Fact]
        public void The_calls_of_an_earlier_database_are_not_marked()
        {
            using var file = new TemporaryDatabase();
            file.Open().LogApiCall(Call(false, 1));
            file.Execute("ALTER TABLE ApiCalls DROP COLUMN IsExplanation");

            Assert.False(file.Open().GetAllCalls().Single().IsExplanation);
        }
    }
}
