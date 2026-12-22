using System;
using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class StoredTextTests
    {
        private static ApiCallData Call(string text) => new()
        {
            Timestamp = DateTime.Now, ProviderId = Provider.OpenAI.Id, Model = "gpt-4o", Cost = 1, RequestSummary = text,
            // Long enough to need pages of its own
            FullRequest = text + new string('x', 20_000), FullResponse = text
        };

        [Fact]
        public void A_key_is_never_in_the_file_as_plain_text()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var settings = database.GetAppSettings();
            settings.ExplainAccount = new ExplainAccount("secret-key-1", "gpt-4o");
            database.SaveAppSettings(settings);

            Assert.False(file.Holds("secret-key-1"));
            Assert.Equal("secret-key-1", file.Open().GetAppSettings().ExplainAccount.ApiKey);
        }

        [Fact]
        public void The_keys_of_an_earlier_database_are_encrypted_once()
        {
            using var file = new TemporaryDatabase();
            file.Open();
            file.Execute(@"
                ALTER TABLE ExplainAccounts RENAME COLUMN ProtectedKey TO ApiKey;
                INSERT INTO ExplainAccounts VALUES ('openai', 'secret-key-1', 'gpt-4o'), ('gemini', '', 'gemini-3.5-flash');
                PRAGMA user_version = 1;");
            Assert.True(file.Holds("secret-key-1"));

            for (int start = 0; start < 2; start++)
            {
                var accounts = file.Open().GetAppSettings().ExplainAccounts;
                Assert.Equal(new ExplainAccount("secret-key-1", "gpt-4o"), accounts["openai"]);
                Assert.Equal(new ExplainAccount("", "gemini-3.5-flash"), accounts["gemini"]);
                Assert.False(file.Holds("secret-key-1"));
            }
        }

        [Theory]
        // Not encrypted at all, and encrypted by something else
        [InlineData("not base 64")]
        [InlineData("AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAA")]
        public void A_key_that_cannot_be_decrypted_counts_as_not_entered(string stored)
        {
            using var file = new TemporaryDatabase();
            file.Open();
            file.Execute($"INSERT INTO ExplainAccounts VALUES ('openai', '{stored}', 'gpt-4o')");

            Assert.Equal(new ExplainAccount("", "gpt-4o"), file.Open().GetAppSettings().ExplainAccount);
        }

        [Fact]
        public void Cleared_calls_are_gone_from_the_file_and_the_settings_stay()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var settings = database.GetAppSettings();
            settings.ExplainAccount = new ExplainAccount("key", "gpt-4o");
            database.SaveAppSettings(settings);
            database.LogApiCall(Call("Private sentence"));
            Assert.True(file.Holds("Private sentence"));

            database.ClearAllData();

            Assert.False(file.Holds("Private sentence"));
            Assert.Empty(database.GetAllCalls());
            Assert.Equal(settings.ExplainAccount, database.GetAppSettings().ExplainAccount);
            Assert.NotNull(database.GetPrices().Find(Provider.OpenAI.Id, "gpt-4o"));
        }

        [Fact]
        public void What_an_earlier_version_left_behind_is_removed_and_the_calls_stay()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            database.LogApiCall(Call("Kept sentence"));
            database.LogApiCall(Call("Private sentence"));
            file.Execute("PRAGMA user_version = 1; DELETE FROM ApiCalls WHERE RequestSummary = 'Private sentence'");
            Assert.True(file.Holds("Private sentence"));

            var call = Assert.Single(file.Open().GetAllCalls());

            Assert.StartsWith("Kept sentence", call.FullRequest);
            Assert.False(file.Holds("Private sentence"));
        }
    }
}
