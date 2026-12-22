using System;
using System.Linq;
using System.Text;
using TradosAIMonitor.Data;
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
                database.LogApiCall(new ApiCallData { Timestamp = new DateTime(2026, 12, day), Model = $"day-{day}" });

            Assert.Equal(new[] { "day-3", "day-4", "day-5" }, database.GetRecentCalls(3).Select(call => call.Model));
        }

        [Fact]
        public void Calls_are_repaired_only_once()
        {
            using var file = new TemporaryDatabase();
            var id = Store(file.Open(), "Ã¼", "Ã¼");

            Assert.Equal("Ã¼", file.Open().GetCallById(id)!.FullRequest);
        }
    }
}
