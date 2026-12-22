using System;
using System.Linq;
using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class PriceRowsTests
    {
        private static ModelPrice Price(string model, double input, bool isOwn = false, string provider = "openai")
        {
            return new ModelPrice(provider, model, input, null, 1, null, new DateTime(2026, 12, 22), isOwn);
        }

        private static readonly PriceBook Prices = new PriceBook(
            new[] { Price("own-not-called", 1, true), Price("both", 2, true) },
            new[] { Price("both", 3), Price("listed", 4), Price("listed-mini", 5), Price("never-called", 6) });

        private static readonly CalledModel[] Called =
        {
            new CalledModel("openai", "listed-2026-01-02", 3),
            new CalledModel("openai", "both", 7),
            new CalledModel("openai", "unknown", 1),
            new CalledModel("openai", "another-unknown", 2)
        };

        [Fact]
        public void The_models_in_use_are_listed_with_those_that_have_no_price_first()
        {
            var rows = PriceRows.Used(Prices, Called);

            Assert.Equal(
                new (string, int, double?)[] { ("another-unknown", 2, null), ("unknown", 1, null), ("both", 7, 2), ("listed-2026-01-02", 3, 4), ("own-not-called", 0, 1) },
                rows.Select(row => (row.ApiModelId, row.Calls, row.Price?.InputPrice)));
        }

        [Theory]
        [InlineData("listed", "listed,listed-2026-01-02,listed-mini")]
        [InlineData(" CALLED ", "never-called,own-not-called")]
        [InlineData("unknown", "unknown,another-unknown")]
        [InlineData("no such model", "")]
        public void A_search_finds_called_and_other_models(string text, string expected)
        {
            Assert.Equal(expected, string.Join(",", PriceRows.Search(Prices, Called, text).Select(row => row.ApiModelId)));
        }

        [Fact]
        public void A_search_finds_all_the_models_of_a_provider()
        {
            var prices = new PriceBook(Array.Empty<ModelPrice>(), new[] { Price("a", 1), Price("b", 1), Price("c", 1, provider: "other") });

            Assert.Equal(new[] { "a", "b" }, PriceRows.Search(prices, Array.Empty<CalledModel>(), "openai").Select(row => row.ApiModelId));
        }

        [Fact]
        public void The_users_price_is_used_before_the_list()
        {
            Assert.True(Prices.Find("openai", "both")!.IsOwn);
            Assert.True(Prices.Find("openai", "both-2026-01-02")!.IsOwn);
            Assert.Null(Prices.FindOwn("openai", "both-2026-01-02"));
            Assert.Null(Prices.Find("other", "both"));
        }

        [Theory]
        [InlineData("1.25", 1.25)]
        [InlineData(" 1,25 ", 1.25)]
        [InlineData("0", 0)]
        [InlineData("10000", 10000)]
        public void A_price_is_read_with_a_point_or_a_comma(string text, double expected)
        {
            Assert.True(PriceText.TryRead(text, out var price));
            Assert.Equal(expected, price);
        }

        [Theory]
        [InlineData("")]
        [InlineData("-1")]
        [InlineData("1.000,50")]
        [InlineData("1e3")]
        [InlineData("10001")]
        [InlineData("NaN")]
        [InlineData("$2")]
        public void Text_that_is_not_a_price_is_refused(string text)
        {
            Assert.False(PriceText.TryRead(text, out _));
        }

        [Theory]
        [InlineData(2.5, "2.50")]
        [InlineData(0.075, "0.075")]
        [InlineData(0.0, "0.00")]
        [InlineData(null, "")]
        public void A_price_is_shown_with_a_point(double? price, string expected)
        {
            Assert.Equal(expected, PriceText.Format(price));
        }
    }
}
