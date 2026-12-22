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

        // The tables as they were before the provider was stored
        private const string WithoutProvider = @"
            ALTER TABLE ApiCalls DROP COLUMN Provider;
            CREATE TABLE Earlier (
                ApiModelId TEXT PRIMARY KEY, ModelName TEXT NOT NULL, InputPrice REAL NOT NULL, CachedInputPrice REAL,
                OutputPrice REAL NOT NULL, LastChecked TEXT NOT NULL, IsUserModified INTEGER DEFAULT 0, Source TEXT);
            INSERT INTO Earlier
                SELECT ApiModelId, ModelName, InputPrice, CachedInputPrice, OutputPrice, LastChecked, IsUserModified, Source FROM ModelPricing;
            DROP TABLE ModelPricing;
            ALTER TABLE Earlier RENAME TO ModelPricing;";

        private static object[] Describe(DatabaseManager database)
        {
            return database.GetAllPricing()
                .Select(price => (object)(price.ProviderId, price.ApiModelId, price.ModelName, price.InputPrice, price.CachedInputPrice,
                    (price.OutputPrice, price.LastChecked, price.IsUserModified, price.Source)))
                .ToArray();
        }

        [Fact]
        public void An_earlier_database_keeps_its_calls_and_prices_and_they_become_OpenAIs()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var id = Store(database, "request", "response");
            database.UpsertPricing(new ModelPricingData { ProviderId = Provider.OpenAI.Id, ApiModelId = "mine", ModelName = "Mine", InputPrice = 3, OutputPrice = 4, LastChecked = new DateTime(2026, 1, 2) });
            database.ApplyListedPrices(new[] { new ListedPrice(Provider.OpenAI.Id, "listed", 1, 0.1, 2) }, "LiteLLM", new DateTime(2026, 3, 4));
            var before = Describe(database);
            file.Execute(WithoutProvider);

            database = file.Open();

            Assert.Equal(before, Describe(database));
            var call = database.GetCallById(id)!;
            Assert.Equal((Provider.OpenAI.Id, "gpt-4o", "request", "response"), (call.ProviderId, call.Model, call.FullRequest, call.FullResponse));
            Assert.Equal(before, Describe(file.Open()));
        }

        [Fact]
        public void A_failed_update_leaves_the_database_as_it_was()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var id = Store(database, "request", "response");
            var before = Describe(database);
            // The name the update uses is taken, so it fails after it has changed the calls
            file.Execute(WithoutProvider + "CREATE TABLE ModelPricingWithProvider (Id INTEGER)");

            Assert.Throws<SqliteException>(() => file.Open());

            // This would fail if the column had been added
            file.Execute("DROP TABLE ModelPricingWithProvider; ALTER TABLE ApiCalls ADD COLUMN Provider TEXT; ALTER TABLE ApiCalls DROP COLUMN Provider");
            database = file.Open();
            Assert.Equal(before, Describe(database));
            Assert.Equal("request", database.GetCallById(id)!.FullRequest);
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
