using Microsoft.Data.Sqlite;
using System;
using System.Linq;
using System.Text;
using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class DatabaseManagerTests
    {
        private static string Misread(string text) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));

        private static long Store(DatabaseManager database, string request, string response)
        {
            var call = new ApiCallData
            {
                Timestamp = new DateTime(2026, 12, 22, 8, 0, 0),
                ProviderId = Provider.OpenAI.Id,
                Model = "gpt-4o",
                RequestSummary = request,
                FullRequest = request,
                FullResponse = response
            };
            database.LogApiCall(call);
            return call.Id;
        }

        [Fact]
        public void Calls_stored_by_an_earlier_version_are_repaired()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var misread = Store(database, Misread("Öffnen"), Misread("日本語"));
            var correct = Store(database, "Grüße", "plain");
            file.Execute("PRAGMA user_version = 0");

            database = file.Open();

            var repaired = database.GetCallById(misread)!;
            Assert.Equal("Öffnen", repaired.RequestSummary);
            Assert.Equal("Öffnen", repaired.FullRequest);
            Assert.Equal("日本語", repaired.FullResponse);
            Assert.Equal("Grüße", database.GetCallById(correct)!.FullRequest);
        }

        [Fact]
        public void The_recent_calls_are_the_latest_ones_oldest_first()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            for (int day = 1; day <= 5; day++)
                database.LogApiCall(new ApiCallData { ProviderId = Provider.OpenAI.Id, Timestamp = new DateTime(2026, 12, day), Model = $"day-{day}" });

            Assert.Equal(new[] { "day-3", "day-4", "day-5" }, database.GetRecentCalls(3).Select(call => call.Model));
        }

        [Fact]
        public void Calls_are_repaired_only_once()
        {
            using var file = new TemporaryDatabase();
            var id = Store(file.Open(), "Ã¼", "Ã¼");

            Assert.Equal("Ã¼", file.Open().GetCallById(id)!.FullRequest);
        }

        // The tables as they were when all prices were in one, without the two columns that came later
        private const string OneTable = @"
            ALTER TABLE ApiCalls DROP COLUMN Provider;
            ALTER TABLE ApiCalls DROP COLUMN CacheWriteTokens;
            ALTER TABLE ApiCalls DROP COLUMN ServiceTier;
            DROP TABLE ExtraRates;
            DROP TABLE PriceList;
            DROP TABLE OwnPrices;
            CREATE TABLE ModelPricing (
                ApiModelId TEXT PRIMARY KEY, ModelName TEXT NOT NULL, InputPrice REAL NOT NULL, CachedInputPrice REAL,
                OutputPrice REAL NOT NULL, LastChecked TEXT NOT NULL, IsUserModified INTEGER DEFAULT 0);
            INSERT INTO ModelPricing VALUES
                ('gpt-4o', 'GPT-4o', 2.5, 1.25, 10, '2026-01-02', 0),
                ('gpt-5', 'GPT-5', 88, NULL, 88, '2099-01-02', 0),
                ('retired', 'Retired', 6, NULL, 7, '2026-01-02', 0),
                ('gpt-4.1', 'GPT-4.1', 9, NULL, 9, '2026-01-02', 1),
                ('mine', 'Mine', 3, 0.5, 4, '2026-01-02', 1),
                ('gpt-5-mini', 'Only the name was changed', 0.25, 0.025, 2, '2026-01-02', 1),
                ('waiting', 'Waiting for a price', 0, NULL, 0, '2026-01-02', 1),
                ('new-model-id', 'New Model', 1, NULL, 2, '2026-01-02', 1);";

        private static (string, double, double?, double, DateTime)[] OwnPrices(DatabaseManager database)
        {
            return database.GetPrices().Own
                .OrderBy(price => price.ApiModelId, StringComparer.Ordinal)
                .Select(price => (price.ApiModelId, price.InputPrice, price.CachedInputPrice, price.OutputPrice, price.Date))
                .ToArray();
        }

        [Fact]
        public void An_earlier_database_keeps_its_calls_and_the_users_prices()
        {
            using var file = new TemporaryDatabase();
            var id = Store(file.Open(), "request", "response");
            file.Execute(OneTable);

            var database = file.Open();

            var date = new DateTime(2026, 1, 2);
            var expected = new (string, double, double?, double, DateTime)[] { ("gpt-4.1", 9, null, 9, date), ("mine", 3, 0.5, 4, date) };
            Assert.Equal(expected, OwnPrices(database));
            var call = database.GetCallById(id)!;
            Assert.Equal((Provider.OpenAI.Id, "gpt-4o", "request", "response"), (call.ProviderId, call.Model, call.FullRequest, call.FullResponse));
            // The installed prices replace the earlier ones in the list, and one that is not installed any more stays
            var prices = database.GetPrices();
            Assert.Equal(1.25, prices.Find(Provider.OpenAI.Id, "gpt-5")!.InputPrice);
            Assert.Equal(6, prices.Find(Provider.OpenAI.Id, "retired")!.InputPrice);
            Assert.Null(prices.Find(Provider.OpenAI.Id, "waiting"));
            Assert.Null(prices.Find(Provider.OpenAI.Id, "new-model-id"));
            // The second start has nothing to move
            Assert.Equal(expected, OwnPrices(file.Open()));
        }

        [Fact]
        public void The_first_versions_did_not_record_the_users_prices()
        {
            using var file = new TemporaryDatabase();
            file.Open();
            file.Execute(OneTable + "ALTER TABLE ModelPricing DROP COLUMN IsUserModified;");

            var prices = file.Open().GetPrices();

            Assert.Empty(prices.Own);
            Assert.Equal(3, prices.Find(Provider.OpenAI.Id, "mine")!.InputPrice);
        }

        [Fact]
        public void A_failed_move_leaves_the_prices_as_they_were()
        {
            using var file = new TemporaryDatabase();
            file.Open();
            // The date of the last price cannot be saved in the list, so the move fails after it has saved the user's prices
            file.Execute(OneTable + @"
                CREATE TABLE PriceList (Provider TEXT, ApiModelId TEXT, InputPrice REAL, CachedInputPrice REAL, OutputPrice REAL,
                    Date TEXT CHECK (Date <> '2020-01-01'), Source TEXT, PRIMARY KEY (Provider, ApiModelId));
                UPDATE ModelPricing SET LastChecked = '2020-01-01' WHERE ApiModelId = 'retired'");

            Assert.Throws<SqliteException>(() => file.Open());

            file.Execute("UPDATE ModelPricing SET LastChecked = '2026-01-02'");
            Assert.Equal(new[] { "gpt-4.1", "mine" }, OwnPrices(file.Open()).Select(price => price.Item1));
        }

        [Fact]
        public void A_price_list_without_extra_rates_gets_the_installed_ones()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var id = Store(database, "request", "response");
            database.SaveOwnPrice(new ModelPrice(Provider.OpenAI.Id, "mine", 3, null, 4, null, new DateTime(2026, 1, 2), true));
            file.Execute(@"
                ALTER TABLE ApiCalls DROP COLUMN CacheWriteTokens;
                ALTER TABLE ApiCalls DROP COLUMN ServiceTier;
                ALTER TABLE PriceList DROP COLUMN CacheWritePrice;
                DROP TABLE ExtraRates;
                UPDATE PriceList SET Source = 'LiteLLM' WHERE ApiModelId = 'gpt-5.6-sol';");

            database = file.Open();

            var prices = database.GetPrices();
            foreach (var installed in DefaultPricing.Prices)
                Assert.Equal(installed.AllRates, prices.Find(installed.ProviderId, installed.ApiModelId)!.AllRates);
            Assert.Equal(3, prices.Find(Provider.OpenAI.Id, "mine")!.InputPrice);
            var call = database.GetCallById(id)!;
            Assert.Equal((0, null, "request"), (call.CacheWriteTokens, call.ServiceTier, call.FullRequest));
        }

        [Fact]
        public void The_tier_and_the_cache_writes_of_a_call_are_read_back()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var call = new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "m", PromptTokens = 9, CachedTokens = 2, CompletionTokens = 3, TotalTokens = 12, CacheWriteTokens = 5, ServiceTier = "flex", Cost = null };
            database.LogApiCall(call);

            var usage = new TokenUsage(9, 2, 3, 12, 5, "flex");
            Assert.Equal(usage, database.GetCallById(call.Id)!.Usage);
            Assert.Equal(usage, database.GetAllCalls().Single().Usage);
            Assert.Equal(usage, database.GetRecentCalls().Single().Usage);
            Assert.Equal(usage, database.GetCallsWithoutPrice().Single().Usage);
        }

        [Fact]
        public void Called_models_are_counted_for_each_provider()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            Store(database, "", "");
            Store(database, "", "");
            database.LogApiCall(new ApiCallData { ProviderId = "other", Model = "gpt-4o" });

            Assert.Equal(
                new[] { new CalledModel(Provider.OpenAI.Id, "gpt-4o", 2), new CalledModel("other", "gpt-4o", 1) },
                database.GetCalledModels().OrderByDescending(model => model.Calls));
        }

        [Fact]
        public void The_provider_of_a_call_is_read_back()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var call = new ApiCallData { ProviderId = "other", Model = "m", Timestamp = new DateTime(2026, 12, 22), Cost = null };
            database.LogApiCall(call);

            Assert.Equal("other", database.GetCallById(call.Id)!.ProviderId);
            Assert.Equal("other", database.GetAllCalls().Single().ProviderId);
            Assert.Equal("other", database.GetRecentCalls().Single().ProviderId);
            Assert.Equal("other", database.GetCallsWithoutPrice().Single().ProviderId);
        }
    }
}
