using System;
using System.Linq;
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

            var call = OpenAIExplainer.ReadCall(database, Request, Response);

            Assert.True(call.IsExplanation);
            Assert.Equal(("gpt-4o", new TokenUsage(1_000_000, 0, 100_000, 1_100_000, 0, "default")), (call.Model, call.Usage));
            Assert.Equal(3.0, call.Cost!.Value, 6);
            Assert.Equal((Request, Response), (call.FullRequest, call.FullResponse));
        }

        [Fact]
        public void An_explanation_by_a_model_without_a_price_has_no_cost()
        {
            using var file = new TemporaryDatabase();

            Assert.Null(OpenAIExplainer.ReadCall(file.Open(), Request.Replace("gpt-4o", "no-such-model"), Response).Cost);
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
