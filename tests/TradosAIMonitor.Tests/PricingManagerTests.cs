using System;
using System.Linq;
using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class PricingManagerTests
    {
        private static long Record(DatabaseManager database, string model, int promptTokens = 1_000_000, int completionTokens = 0)
        {
            var call = new ApiCallData
            {
                Timestamp = new DateTime(2026, 12, 22, 8, 0, 0),
                ProviderId = Provider.OpenAI.Id,
                Model = model,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                TotalTokens = promptTokens + completionTokens,
                Cost = new PricingManager(database).CalculateCost(Provider.OpenAI.Id, model, promptTokens, completionTokens)
            };
            database.LogApiCall(call);
            return call.Id;
        }

        private static ModelPrice Price(string model, double input, double output)
        {
            return new ModelPrice(Provider.OpenAI.Id, model, input, null, output, null, DateTime.Today, true);
        }

        [Fact]
        public void The_cost_uses_the_input_cached_and_output_prices()
        {
            using var file = new TemporaryDatabase();

            var cost = new PricingManager(file.Open()).CalculateCost(Provider.OpenAI.Id, "gpt-4o", 1_000_000, 100_000, 400_000);

            Assert.Equal(0.6 * 2.50 + 0.4 * 1.25 + 0.1 * 10.00, cost!.Value, 6);
        }

        [Fact]
        public void A_model_with_no_price_has_no_cost()
        {
            using var file = new TemporaryDatabase();

            Assert.Null(new PricingManager(file.Open()).CalculateCost(Provider.OpenAI.Id, "no-such-model", 100, 10));
        }

        [Fact]
        public void A_call_that_used_nothing_cost_nothing()
        {
            using var file = new TemporaryDatabase();

            Assert.Equal(0.0, new PricingManager(file.Open()).CalculateCost(Provider.OpenAI.Id, "no-such-model", 0, 0));
        }

        [Fact]
        public void A_dated_name_uses_the_price_of_the_name_without_the_date()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();

            Assert.Equal("gpt-5.5", database.GetPrices().Find(Provider.OpenAI.Id, "gpt-5.5-2026-04-23")!.ApiModelId);
            Assert.Equal("gpt-4o-2024-05-13", database.GetPrices().Find(Provider.OpenAI.Id, "gpt-4o-2024-05-13")!.ApiModelId);
            Assert.Null(database.GetPrices().Find(Provider.OpenAI.Id, "gpt-5.5-other"));
        }

        [Fact]
        public void A_call_with_no_price_is_kept_out_of_the_total()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            Record(database, "gpt-4o");
            var id = Record(database, "no-such-model");

            var statistics = database.GetStatistics();

            Assert.Equal((2, 1), (statistics.TotalCalls, statistics.CallsWithoutPrice));
            Assert.Equal(2.50, statistics.TotalCost, 6);
            Assert.Null(database.GetCallById(id)!.Cost);
            Assert.Null(database.GetAllCalls().Single(call => call.Id == id).Cost);
            Assert.Null(database.GetRecentCalls().Single(call => call.Id == id).Cost);
        }

        [Fact]
        public void Entering_a_price_gives_a_cost_only_to_calls_that_had_none()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var priced = Record(database, "gpt-4o");
            var unpriced = Record(database, "new-model", 1_000_000, 1_000_000);
            var other = Record(database, "no-such-model");
            database.SaveOwnPrice(Price("gpt-4o", 99, 99));
            database.SaveOwnPrice(Price("new-model", 3, 4));

            new PricingManager(database).PriceRecordedCalls();

            Assert.Equal(2.50, database.GetCallById(priced)!.Cost!.Value, 6);
            Assert.Equal(7.00, database.GetCallById(unpriced)!.Cost!.Value, 6);
            Assert.Null(database.GetCallById(other)!.Cost);
        }

        [Fact]
        public void Calls_an_earlier_version_stored_as_free_are_marked()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var free = Record(database, "no-such-model");
            var refused = Record(database, "no-such-model", 0, 0);
            var priced = Record(database, "gpt-4o");
            file.Execute("ALTER TABLE ApiCalls DROP COLUMN PriceMissing");

            database = file.Open();

            Assert.Null(database.GetCallById(free)!.Cost);
            Assert.Equal(0.0, database.GetCallById(refused)!.Cost);
            Assert.Equal(2.50, database.GetCallById(priced)!.Cost!.Value, 6);
        }

        [Fact]
        public void A_model_with_a_price_of_zero_is_free()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var id = Record(database, "local-model");
            database.SaveOwnPrice(Price("local-model", 0, 0));

            new PricingManager(database).PriceRecordedCalls();

            Assert.Equal(0.0, database.GetCallById(id)!.Cost);
        }

        [Fact]
        public void Removing_the_users_price_brings_back_the_one_in_the_list()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            database.SaveOwnPrice(Price("gpt-4o", 8, 8));
            database.SaveOwnPrice(Price("gpt-4o", 9, 9));
            Assert.Equal(9, database.GetPrices().Find(Provider.OpenAI.Id, "gpt-4o")!.InputPrice);

            database.DeleteOwnPrice(Provider.OpenAI.Id, "gpt-4o");

            Assert.Equal(DefaultPricing.Find(Provider.OpenAI.Id, "gpt-4o"), database.GetPrices().Find(Provider.OpenAI.Id, "gpt-4o"));
        }

        [Fact]
        public void The_same_model_name_has_a_price_for_each_provider()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var other = Price("gpt-4o", 7, 7) with { ProviderId = "other" };
            var call = new ApiCallData { ProviderId = "other", Model = "gpt-4o", PromptTokens = 1_000_000, TotalTokens = 1_000_000, Cost = null };
            database.LogApiCall(call);
            var pricing = new PricingManager(database);
            Assert.Null(pricing.CalculateCost("other", "gpt-4o", 1_000_000, 0));

            database.SaveOwnPrice(other);
            pricing.PriceRecordedCalls();

            Assert.Equal(7.0, database.GetCallById(call.Id)!.Cost!.Value, 6);
            Assert.Equal(2.5, pricing.CalculateCost(Provider.OpenAI.Id, "gpt-4o", 1_000_000, 0)!.Value, 6);

            database.DeleteOwnPrice("other", "gpt-4o");

            Assert.Null(database.GetPrices().Find("other", "gpt-4o"));
            Assert.Equal(2.5, database.GetPrices().Find(Provider.OpenAI.Id, "gpt-4o")!.InputPrice);
        }
    }
}
