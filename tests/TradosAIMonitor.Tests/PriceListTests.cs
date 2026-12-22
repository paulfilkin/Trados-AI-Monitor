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

        private static readonly DateTime Today = new DateTime(2027, 1, 2);

        private static ModelPrice Listed(string model, double input, double? cached, double output)
        {
            return new ModelPrice(Provider.OpenAI.Id, model, input, cached, output, "LiteLLM", Today, false);
        }

        private static ModelPrice Own(string model, double input, double output)
        {
            return new ModelPrice(Provider.OpenAI.Id, model, input, null, output, null, Today, true);
        }

        private static string List(params string[] entries) => "{" + string.Join(",", entries) + "}";

        [Fact]
        public void Prices_are_read_per_million_tokens()
        {
            var prices = PriceList.Read(List(
                Entry("model-a", "2.4999999999999998e-06", "1e-05", ", \"cache_read_input_token_cost\": 1.25e-06"),
                Entry("model-b")), Today);

            Assert.Equal(new[] { Listed("model-a", 2.5, 1.25, 10), Listed("model-b", 2.5, null, 10) }, prices);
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
                Entry("no-price", "null")), Today);

            Assert.Equal("wanted", Assert.Single(prices).ApiModelId);
        }

        [Fact]
        public void A_dated_name_is_read_only_when_its_price_differs()
        {
            var prices = PriceList.Read(List(
                Entry("gpt-4o"),
                Entry("gpt-4o-2024-08-06"),
                Entry("gpt-4o-2024-05-13", "5e-06"),
                Entry("alone-2024-05-13")), Today);

            Assert.Equal(new[] { "alone-2024-05-13", "gpt-4o", "gpt-4o-2024-05-13" }, prices.Select(price => price.ApiModelId));
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("{}")]
        public void A_list_that_cannot_be_read_is_refused(string json)
        {
            Assert.Throws<InvalidDataException>(() => PriceList.Read(json, Today));
        }

        [Theory]
        [InlineData("-1e-06")]
        [InlineData("\"2.5e-06\"")]
        [InlineData("2.5")]
        [InlineData("1e999")]
        public void A_price_that_cannot_be_used_refuses_the_whole_list(string input)
        {
            Assert.Throws<InvalidDataException>(() => PriceList.Read(List(Entry("good"), Entry("bad", input)), Today));
        }

        [Fact]
        public void Only_changes_to_the_models_in_use_are_shown()
        {
            var prices = new PriceBook(
                new[] { Own("mine", 9, 9) },
                new[] { Listed("same", 1, null, 2), Listed("dearer", 1, null, 2), Listed("mine", 1, null, 2), Listed("not-called", 1, null, 2), Listed("left-out", 1, null, 2) });
            var list = new[] { Listed("same", 1, null, 2), Listed("dearer", 3, 1, 2), Listed("mine", 3, null, 2), Listed("not-called", 3, null, 2), Listed("had-none", 5, null, 6) };
            var called = new[] { "same", "dearer-2026-01-02", "mine", "left-out", "had-none", "still-none" }.Select(model => new CalledModel(Provider.OpenAI.Id, model, 1));

            var changes = PriceList.Compare(prices, list, called);

            Assert.Equal(
                new (string, double?, double)[] { ("dearer-2026-01-02", 1, 3), ("had-none", null, 5) },
                changes.Select(change => (change.ApiModelId, change.Current?.InputPrice, change.New.InputPrice)));
        }

        [Fact]
        public void Updating_the_list_leaves_the_users_prices_and_the_recorded_costs()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var call = new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "gpt-5", PromptTokens = 10, TotalTokens = 10, Cost = 0.5 };
            database.LogApiCall(call);
            database.SaveOwnPrice(Own("gpt-4o", 99, 99));

            database.UpdatePriceList(new[] { Listed("gpt-4o", 1, null, 9), Listed("gpt-5", 1, null, 9), Listed("brand-new", 1, 0.1, 2) });
            new PricingManager(database).PriceRecordedCalls();

            var prices = database.GetPrices();
            Assert.Equal(Own("gpt-4o", 99, 99), prices.Find(Provider.OpenAI.Id, "gpt-4o"));
            Assert.Equal(Listed("gpt-5", 1, null, 9), prices.Find(Provider.OpenAI.Id, "gpt-5"));
            Assert.Equal(Listed("brand-new", 1, 0.1, 2), prices.Find(Provider.OpenAI.Id, "brand-new"));
            Assert.Null(prices.Find(Provider.OpenAI.Id, "gpt-4.1")!.Source);
            Assert.Equal(0.5, database.GetCallById(call.Id)!.Cost);
        }

        [Fact]
        public void New_installed_prices_do_not_replace_a_later_fetched_price()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var installed = DateTime.Parse(DefaultPricing.Version);
            database.SaveOwnPrice(Own("gpt-4.1", 99, 99));
            database.UpdatePriceList(new[] { Listed("gpt-5", 7, null, 7) with { Date = installed.AddDays(1) } });
            file.Execute(@"
                UPDATE PriceList SET InputPrice = 7, Source = 'LiteLLM', Date = '2020-01-01' WHERE ApiModelId = 'gpt-4o';
                DELETE FROM PriceList WHERE ApiModelId = 'gpt-5.5'");

            // Nothing changes until the application brings newer prices
            Assert.Equal(7, file.Open().GetPrices().Find(Provider.OpenAI.Id, "gpt-4o")!.InputPrice);
            file.Execute("UPDATE AppSettings SET DefaultPricingVersion = '2020-01-01'");
            var prices = file.Open().GetPrices();

            Assert.Equal(7, prices.Find(Provider.OpenAI.Id, "gpt-5")!.InputPrice);
            Assert.Equal(DefaultPricing.Find(Provider.OpenAI.Id, "gpt-4o"), prices.Find(Provider.OpenAI.Id, "gpt-4o"));
            Assert.NotNull(prices.Find(Provider.OpenAI.Id, "gpt-5.5"));
            Assert.Equal(99, prices.Find(Provider.OpenAI.Id, "gpt-4.1")!.InputPrice);
        }
    }
}
