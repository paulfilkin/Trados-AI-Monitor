using System;
using System.IO;
using System.Linq;
using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class PriceListTests
    {
        private static string Entry(string id, string input = "2.5e-06", string output = "1e-05", string more = "", string provider = "openai", string mode = "chat")
        {
            return $"\"{id}\": {{\"input_cost_per_token\": {input}, \"output_cost_per_token\": {output}, \"litellm_provider\": \"{provider}\", \"mode\": \"{mode}\"{more}}}";
        }

        private static string List(params string[] entries) => "{" + string.Join(",", entries) + "}";

        [Fact]
        public void Prices_are_read_per_million_tokens()
        {
            var prices = PriceList.Read(List(
                Entry("model-a", "2.4999999999999998e-06", "1e-05", ", \"cache_read_input_token_cost\": 1.25e-06"),
                Entry("model-b")));

            Assert.Equal(new[] { new ListedPrice(Provider.OpenAI.Id, "model-a", 2.5, 1.25, 10), new ListedPrice(Provider.OpenAI.Id, "model-b", 2.5, null, 10) }, prices);
        }

        [Fact]
        public void Only_models_whose_calls_are_recorded_are_read()
        {
            var prices = PriceList.Read(List(
                "\"sample_spec\": {\"litellm_provider\": \"one of the providers\", \"input_cost_per_token\": \"text\"}",
                Entry("wanted"),
                Entry("claude", provider: "anthropic"),
                Entry("pro", mode: "responses"),
                Entry("openai/other-name"),
                Entry("ft:gpt-4o"),
                Entry("audio", more: ", \"input_cost_per_audio_token\": 4e-05"),
                Entry("no-price", "null")));

            Assert.Equal("wanted", Assert.Single(prices).ApiModelId);
        }

        [Fact]
        public void A_dated_name_is_read_only_when_its_price_differs()
        {
            var prices = PriceList.Read(List(
                Entry("gpt-4o"),
                Entry("gpt-4o-2024-08-06"),
                Entry("gpt-4o-2024-05-13", "5e-06"),
                Entry("alone-2024-05-13")));

            Assert.Equal(new[] { "alone-2024-05-13", "gpt-4o", "gpt-4o-2024-05-13" }, prices.Select(price => price.ApiModelId));
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("{}")]
        public void A_list_that_cannot_be_read_is_refused(string json)
        {
            Assert.Throws<InvalidDataException>(() => PriceList.Read(json));
        }

        [Theory]
        [InlineData("-1e-06")]
        [InlineData("\"2.5e-06\"")]
        [InlineData("2.5")]
        [InlineData("1e999")]
        public void A_price_that_cannot_be_used_refuses_the_whole_list(string input)
        {
            Assert.Throws<InvalidDataException>(() => PriceList.Read(List(Entry("good"), Entry("bad", input))));
        }

        [Fact]
        public void Only_new_and_different_prices_are_offered_and_edited_ones_start_unticked()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            database.UpsertPricing(new ModelPricingData { ProviderId = Provider.OpenAI.Id, ApiModelId = "gpt-4.1", ModelName = "Mine", InputPrice = 9, OutputPrice = 9, LastChecked = DateTime.Today });

            var changes = PriceList.Compare(database.GetAllPricing(), new[]
            {
                new ListedPrice(Provider.OpenAI.Id, "gpt-4o", 2.5, 1.25, 10),
                new ListedPrice(Provider.OpenAI.Id, "gpt-5", 1, 0.125, 10),
                new ListedPrice(Provider.OpenAI.Id, "gpt-4.1", 2, 0.5, 8),
                new ListedPrice(Provider.OpenAI.Id, "brand-new", 1, null, 2)
            });

            Assert.Equal(
                new[] { ("gpt-5", true), ("gpt-4.1", false), ("brand-new", true) },
                changes.Select(change => (change.Listed.ApiModelId, change.IsSelected)));
        }

        [Fact]
        public void Saved_prices_have_their_source_and_date_and_keep_the_name()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();

            database.ApplyListedPrices(
                new[] { new ListedPrice(Provider.OpenAI.Id, "gpt-5", 1, null, 9), new ListedPrice(Provider.OpenAI.Id, "brand-new", 1, 0.1, 2) }, "LiteLLM", new DateTime(2027, 1, 2));

            var changed = database.GetPricing(Provider.OpenAI.Id, "gpt-5")!;
            Assert.Equal(("GPT-5", 1.0, null, 9.0), (changed.ModelName, changed.InputPrice, changed.CachedInputPrice, changed.OutputPrice));
            Assert.Equal(("LiteLLM", new DateTime(2027, 1, 2), false), (changed.Source, changed.LastChecked, changed.IsUserModified));
            Assert.Equal("brand-new", database.GetPricing(Provider.OpenAI.Id, "brand-new")!.ModelName);
            Assert.Null(database.GetPricing(Provider.OpenAI.Id, "gpt-4o")!.Source);
        }

        [Fact]
        public void An_update_of_the_installed_prices_does_not_replace_a_later_fetched_price()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var later = DateTime.Parse(DefaultPricing.Version).AddDays(1);
            database.ApplyListedPrices(new[] { new ListedPrice(Provider.OpenAI.Id, "gpt-5", 7, null, 7) }, "LiteLLM", later);
            database.ApplyListedPrices(new[] { new ListedPrice(Provider.OpenAI.Id, "gpt-4o", 7, null, 7) }, "LiteLLM", later.AddDays(-9));

            database.ApplyDefaultPricingUpdates();

            Assert.Equal(7, database.GetPricing(Provider.OpenAI.Id, "gpt-5")!.InputPrice);
            Assert.Equal(2.5, database.GetPricing(Provider.OpenAI.Id, "gpt-4o")!.InputPrice);
            Assert.Null(database.GetPricing(Provider.OpenAI.Id, "gpt-4o")!.Source);
        }
    }
}
