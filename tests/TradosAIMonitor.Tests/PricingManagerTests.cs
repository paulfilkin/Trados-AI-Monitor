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
                Cost = new PricingManager(database).CalculateCost(Provider.OpenAI.Id, model, Used(promptTokens, completionTokens))
            };
            database.LogApiCall(call);
            return call.Id;
        }

        private static void AssertSame(ModelPrice expected, ModelPrice actual)
        {
            Assert.Equal(expected.AllRates, actual.AllRates);
            Assert.Equal((expected.Source, expected.Date, expected.IsOwn), (actual.Source, actual.Date, actual.IsOwn));
        }

        private static TokenUsage Used(int promptTokens, int completionTokens) => new TokenUsage(promptTokens, 0, completionTokens, promptTokens + completionTokens);

        private static ModelPrice Price(string model, double input, double output)
        {
            return new ModelPrice(Provider.OpenAI.Id, model, input, null, output, null, DateTime.Today, true);
        }

        [Fact]
        public void The_cost_uses_the_input_cached_and_output_prices()
        {
            using var file = new TemporaryDatabase();

            var cost = new PricingManager(file.Open()).CalculateCost(Provider.OpenAI.Id, "gpt-4o", new TokenUsage(1_000_000, 400_000, 100_000, 1_100_000));

            Assert.Equal(0.6 * 2.50 + 0.4 * 1.25 + 0.1 * 10.00, cost!.Value, 6);
        }

        [Fact]
        public void A_model_with_no_price_has_no_cost()
        {
            using var file = new TemporaryDatabase();

            Assert.Null(new PricingManager(file.Open()).CalculateCost(Provider.OpenAI.Id, "no-such-model", Used(100, 10)));
        }

        [Fact]
        public void A_call_that_used_nothing_cost_nothing()
        {
            using var file = new TemporaryDatabase();

            Assert.Equal(0.0, new PricingManager(file.Open()).CalculateCost(Provider.OpenAI.Id, "no-such-model", Used(0, 0)));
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

        // Prices of gpt-5.6-sol: input 5, cached 0.5, cache write 6.25, output 30. A long prompt costs twice as much and its output half as much again
        [Theory]
        [InlineData("gpt-5.6-sol", null, 100_000, 0.5 + 0.3)]
        [InlineData("gpt-5.6-sol", "default", 272_000, 1.36 + 0.3)]
        [InlineData("gpt-5.6-sol", "default", 272_001, 2.72001 + 0.45)]
        [InlineData("gpt-5.6-sol", "auto", 100_000, 0.5 + 0.3)]
        [InlineData("gpt-5.6-sol", "priority", 100_000, 1.0 + 0.6)]
        [InlineData("gpt-5.6-sol", "fast", 100_000, 1.0 + 0.6)]
        [InlineData("gpt-5.6-sol", "priority", 300_000, 6.0 + 0.9)]
        [InlineData("gpt-5.6-sol", "flex", 100_000, 0.25 + 0.15)]
        [InlineData("gpt-5.6-sol", "flex", 300_000, 1.5 + 0.225)]
        [InlineData("gpt-5.6-sol-2026-07-01", "flex", 100_000, 0.25 + 0.15)]
        [InlineData("gpt-4.1", "default", 300_000, 0.6 + 0.08)] // The same price at any length
        [InlineData("gpt-5.6-sol", "scale", 100_000, null)]
        [InlineData("gpt-5.5", "priority", 300_000, null)] // OpenAI has no price for this
        public void The_cost_uses_the_rates_of_the_tier_and_the_length_of_the_prompt(string model, string? tier, int promptTokens, double? expected)
        {
            using var file = new TemporaryDatabase();

            var cost = new PricingManager(file.Open()).CalculateCost(Provider.OpenAI.Id, model, Used(promptTokens, 10_000) with { ServiceTier = tier });

            Assert.Equal(expected.HasValue, cost.HasValue);
            Assert.Equal(expected ?? 0, cost ?? 0, 6);
        }

        [Theory]
        [InlineData("gpt-5.6-sol", "default", 0.03 * 5 + 0.02 * 0.5 + 0.05 * 6.25)]
        [InlineData("gpt-5.6-sol", "priority", 0.03 * 10 + 0.02 * 1 + 0.05 * 12.5)]
        [InlineData("gpt-5.5", "default", 0.03 * 5 + 0.02 * 0.5 + 0.05 * 5)] // Writing to the cache costs nothing extra
        public void Each_prompt_token_is_charged_once(string model, string tier, double expected)
        {
            using var file = new TemporaryDatabase();

            var cost = new PricingManager(file.Open()).CalculateCost(Provider.OpenAI.Id, model, new TokenUsage(100_000, 20_000, 0, 100_000, 50_000, tier));

            Assert.Equal(expected, cost!.Value, 6);
        }

        // Prices of claude-haiku-5-5: input 0.10, cached 0.01, cache write 0.125, output 0.50. Above 100,000 prompt tokens all are five times that
        [Theory]
        [InlineData("claude-haiku-5-5", 50_000, "standard", 0.003 + 0.0005 + 0.0025 + 0.005)]
        [InlineData("claude-haiku-5-5-20261001", 50_000, null, 0.003 + 0.0005 + 0.0025 + 0.005)]
        [InlineData("claude-haiku-5-5", 50_001, "standard", (0.003 + 0.00050001 + 0.0025 + 0.005) * 5)]
        [InlineData("claude-haiku-5-5", 50_000, "priority", null)]
        [InlineData("claude-haiku-5-5", 50_000, "batch", null)]
        [InlineData("claude-haiku-5-5", 50_000, "fast-mode", null)]
        [InlineData("claude-haiku-5-5", 50_000, "us-only", null)]
        [InlineData("claude-haiku-5-5", 50_000, "1h-cache", null)]
        public void A_Claude_call_is_priced_with_its_cached_tokens(string model, int cachedTokens, string? tier, double? expected)
        {
            using var file = new TemporaryDatabase();

            // 30,000 plain tokens and 20,000 written to the cache
            var cost = new PricingManager(file.Open()).CalculateCost(Provider.Anthropic.Id, model, new TokenUsage(50_000 + cachedTokens, cachedTokens, 10_000, 60_000 + cachedTokens, 20_000, tier));

            Assert.Equal(expected.HasValue, cost.HasValue);
            Assert.Equal(expected ?? 0, cost ?? 0, 6);
        }

        // Prices of gemini-3.1-pro-preview: input 2, cached 0.2, output 12. Above 200,000 prompt tokens: 4, 0.4 and 18
        [Theory]
        [InlineData("standard", 200_000, 0.2 + 0.02 + 0.12)]
        [InlineData(null, 200_001, 0.400004 + 0.04 + 0.18)]
        [InlineData("priority", 200_000, 0.36 + 0.036 + 0.216)]
        [InlineData("flex", 300_000, 0.4 + 0.04 + 0.09)]
        [InlineData("batch", 200_000, null)]
        public void A_Gemini_call_has_the_rates_of_its_tier_and_length(string? tier, int promptTokens, double? expected)
        {
            using var file = new TemporaryDatabase();

            var cost = new PricingManager(file.Open()).CalculateCost(Provider.Gemini.Id, "gemini-3.1-pro-preview", new TokenUsage(promptTokens, 100_000, 10_000, promptTokens + 10_000, 0, tier));

            Assert.Equal(expected.HasValue, cost.HasValue);
            Assert.Equal(expected ?? 0, cost ?? 0, 6);
        }

        [Fact]
        public void Cache_writes_beyond_the_prompt_tokens_do_not_lower_the_cost()
        {
            Assert.Equal(6.25, new TokenRates(5, 0.5, 6.25, 30).CostOf(new TokenUsage(100, 0, 0, 100, 1_000_000)), 6);
        }

        [Fact]
        public void The_users_price_is_used_as_entered_for_every_call()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            database.SaveOwnPrice(Price("gpt-5.6-sol", 2, 3));

            var cost = new PricingManager(database).CalculateCost(Provider.OpenAI.Id, "gpt-5.6-sol", new TokenUsage(1_000_000, 0, 1_000_000, 2_000_000, 500_000, "scale"));

            Assert.Equal(5.0, cost!.Value, 6);
        }

        [Fact]
        public void A_call_priced_later_gets_the_rates_of_its_tier()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var call = new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "later", PromptTokens = 1_000_000, CacheWriteTokens = 1_000_000, TotalTokens = 1_000_000, ServiceTier = "flex", Cost = null };
            var unknown = new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "later", PromptTokens = 1_000_000, TotalTokens = 1_000_000, ServiceTier = "scale", Cost = null };
            database.LogApiCall(call);
            database.LogApiCall(unknown);
            database.UpdatePriceList(new[]
            {
                new ModelPrice(Provider.OpenAI.Id, "later", 8, null, 9, "LiteLLM", DateTime.Today, false)
                {
                    ExtraRates = new[] { new TierRates(ServiceTier.Flex, 0, new TokenRates(4, null, 5, 6)) }
                }
            });

            new PricingManager(database).PriceRecordedCalls();

            Assert.Equal(5.0, database.GetCallById(call.Id)!.Cost!.Value, 6);
            Assert.Null(database.GetCallById(unknown.Id)!.Cost);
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

            AssertSame(DefaultPricing.Find(Provider.OpenAI.Id, "gpt-4o")!, database.GetPrices().Find(Provider.OpenAI.Id, "gpt-4o")!);
            Assert.NotEmpty(database.GetPrices().Find(Provider.OpenAI.Id, "gpt-4o")!.ExtraRates);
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
            Assert.Null(pricing.CalculateCost("other", "gpt-4o", Used(1_000_000, 0)));

            database.SaveOwnPrice(other);
            pricing.PriceRecordedCalls();

            Assert.Equal(7.0, database.GetCallById(call.Id)!.Cost!.Value, 6);
            Assert.Equal(2.5, pricing.CalculateCost(Provider.OpenAI.Id, "gpt-4o", Used(1_000_000, 0))!.Value, 6);

            database.DeleteOwnPrice("other", "gpt-4o");

            Assert.Null(database.GetPrices().Find("other", "gpt-4o"));
            Assert.Equal(2.5, database.GetPrices().Find(Provider.OpenAI.Id, "gpt-4o")!.InputPrice);
        }
    }
}
