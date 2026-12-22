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

            Assert.Equal(new[] { ("model-a", new TokenRates(2.5, 1.25, null, 10)), ("model-b", new TokenRates(2.5, null, null, 10)) },
                prices.Select(price => (price.ApiModelId, Assert.Single(price.AllRates).Rates)));
        }

        [Fact]
        public void Only_models_whose_calls_are_recorded_are_read()
        {
            var prices = PriceList.Read(List(
                "\"sample_spec\": {\"litellm_provider\": \"one of the providers\", \"input_cost_per_token\": \"text\"}",
                Entry("wanted"),
                Entry("grok", provider: "xai"),
                Entry("pro", mode: "responses"),
                Entry("openai/other-name"),
                Entry("ft:gpt-4o"),
                Entry("audio", more: ", \"input_cost_per_audio_token\": 4e-05"),
                Entry("no-price", "null")), Today);

            Assert.Equal("wanted", Assert.Single(prices).ApiModelId);
        }

        [Fact]
        public void Claude_models_are_read_with_their_cache_and_long_prompt_prices()
        {
            const string more = """
                , "cache_read_input_token_cost": 1e-08, "cache_creation_input_token_cost": 1.25e-07, "cache_creation_input_token_cost_above_1hr": 2e-07
                , "input_cost_per_token_above_100k_tokens": 5e-07, "output_cost_per_token_above_100k_tokens": 2.5e-06
                , "cache_read_input_token_cost_above_100k_tokens": 5e-08, "cache_creation_input_token_cost_above_100k_tokens": 6.25e-07
                , "cache_creation_input_token_cost_above_1hr_above_100k_tokens": 1e-06, "input_cost_per_token_above_100k_tokens_batches": 2.5e-07
                , "provider_specific_entry": {"us": 1.1, "fast": 2}
                """;

            var prices = PriceList.Read(List(
                Entry("gpt-4o"),
                Entry("claude-haiku-5-5", "1e-07", "5e-07", more, "anthropic"),
                Entry("claude-haiku-5-5-20261001", "1e-07", "5e-07", more, "anthropic")), Today);

            Assert.Equal(new[] { ("anthropic", "claude-haiku-5-5"), ("openai", "gpt-4o") }, prices.Select(price => (price.ProviderId, price.ApiModelId)));
            Assert.Equal(DefaultPricing.Find("anthropic", "claude-haiku-5-5")!.AllRates, prices[0].AllRates);
        }

        [Fact]
        public void Gemini_models_are_read_without_their_prefix_and_only_while_they_are_served()
        {
            const string audio = ", \"input_cost_per_audio_token\": 1e-06";
            static string Retired(string date) => $", \"deprecation_date\": \"{date}\"";

            var prices = PriceList.Read(List(
                Entry("gemini/gemini-current", more: audio + Retired("2027-01-03"), provider: "gemini"),
                Entry("gemini-current", "9e-06", provider: "gemini"),
                Entry("gemini/gemini-retired", more: Retired("2027-01-02"), provider: "gemini"),
                Entry("gemini/gemini-speech", more: ", \"output_cost_per_audio_token\": 1e-06", provider: "gemini"),
                Entry("gemini/lyria", provider: "gemini")), Today);

            var price = Assert.Single(prices);
            Assert.Equal(("gemini", "gemini-current", 2.5), (price.ProviderId, price.ApiModelId, price.InputPrice));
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
                new (string, double?, double?)[] { ("dearer-2026-01-02", 1, 3), ("had-none", null, 5) },
                changes.Select(change => (change.ApiModelId, change.Current?.InputPrice, change.New?.InputPrice)));
        }

        [Fact]
        public void Changes_to_the_extra_rates_are_shown_one_by_one()
        {
            static ModelPrice Priced(params TierRates[] extraRates) => Listed("m", 1, null, 2) with { ExtraRates = extraRates };
            static TierRates Rates(string tier, int above, double input) => new TierRates(tier, above, new TokenRates(input, null, null, 9));
            var prices = new PriceBook(Array.Empty<ModelPrice>(), new[] { Priced(Rates("priority", 0, 3), Rates("flex", 0, 4), Rates("default", 200_000, 5)) });

            var changes = PriceList.Compare(prices, new[] { Priced(Rates("priority", 0, 3), Rates("flex", 0, 6), Rates("flex", 200_000, 7)) }, new[] { new CalledModel(Provider.OpenAI.Id, "m", 1) });

            Assert.Equal(
                new (string, int, double?, double?)[] { ("flex", 0, 4, 6), ("flex", 200_000, null, 7), ("default", 200_000, 5, null) },
                changes.Select(change => (change.Tier, change.AbovePromptTokens, change.Current?.InputPrice, change.New?.InputPrice)));
        }

        [Fact]
        public void The_extra_rates_are_read()
        {
            var price = Assert.Single(PriceList.Read(List(Entry("m", more: """
                , "cache_creation_input_token_cost": 3e-06, "cache_creation_input_token_cost_above_12hr": 9e-06
                , "input_cost_per_token_flex": 1e-06, "output_cost_per_token_flex": 2e-06, "cache_read_input_token_cost_flex": 1e-07
                , "input_cost_per_token_above_272k_tokens": 5e-06, "output_cost_per_token_above_272k_tokens": 6e-06, "cache_creation_input_token_cost_above_272k_tokens": 7e-06
                , "input_cost_per_token_above_272k_tokens_priority": 8e-06, "output_cost_per_token_above_272k_tokens_priority": 9e-06
                , "input_cost_per_token_batches": 1e-06, "output_cost_per_token_batches": 2e-06
                , "input_cost_per_token_priority": 1e-06
                """)), Today));

            Assert.Equal(
                new[]
                {
                    new TierRates("default", 0, new TokenRates(2.5, null, 3, 10)),
                    new TierRates("default", 272_000, new TokenRates(5, null, 7, 6)),
                    new TierRates("priority", 272_000, new TokenRates(8, null, null, 9)),
                    new TierRates("flex", 0, new TokenRates(1, 0.1, null, 2))
                },
                price.AllRates);
        }

        [Fact]
        public void A_dated_name_with_other_extra_rates_is_kept()
        {
            const string flex = ", \"input_cost_per_token_flex\": 1e-06, \"output_cost_per_token_flex\": 2e-06";

            Assert.Equal(new[] { "m", "m-2026-01-01" }, PriceList.Read(List(Entry("m", more: flex), Entry("m-2026-01-01"), Entry("m-2026-02-02", more: flex)), Today).Select(price => price.ApiModelId));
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
            Assert.Equal(99, prices.Find(Provider.OpenAI.Id, "gpt-4o")!.InputPrice);
            // The installed extra rates of the model went with its old price
            Assert.Equal(new TokenRates(1, null, null, 9), Assert.Single(prices.Find(Provider.OpenAI.Id, "gpt-5")!.AllRates).Rates);
            Assert.Equal(("LiteLLM", Today), (prices.Find(Provider.OpenAI.Id, "gpt-5")!.Source, prices.Find(Provider.OpenAI.Id, "gpt-5")!.Date));
            Assert.Equal(new TokenRates(1, 0.1, null, 2), prices.Find(Provider.OpenAI.Id, "brand-new")!.AllRates.First().Rates);
            Assert.Null(prices.Find(Provider.OpenAI.Id, "gpt-4.1")!.Source);
            Assert.Equal(0.5, database.GetCallById(call.Id)!.Cost);
        }

        [Fact]
        public void New_installed_prices_do_not_replace_a_later_fetched_price()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var installed = DefaultPricing.Checked;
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
            Assert.Equal(DefaultPricing.Find(Provider.OpenAI.Id, "gpt-4o")!.AllRates, prices.Find(Provider.OpenAI.Id, "gpt-4o")!.AllRates);
            Assert.Null(prices.Find(Provider.OpenAI.Id, "gpt-4o")!.Source);
            Assert.NotNull(prices.Find(Provider.OpenAI.Id, "gpt-5.5"));
            Assert.Equal(99, prices.Find(Provider.OpenAI.Id, "gpt-4.1")!.InputPrice);
        }
    }
}
