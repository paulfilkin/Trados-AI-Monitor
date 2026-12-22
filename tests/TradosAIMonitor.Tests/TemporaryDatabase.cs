using Microsoft.Data.Sqlite;
using System;
using System.IO;
using System.Text;
using TradosAIMonitor.Data;

namespace TradosAIMonitor.Tests
{
    /// <summary>
    /// A database in the temporary folder, deleted afterwards. The user's own is never opened.
    /// </summary>
    public sealed class TemporaryDatabase : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"TradosAIMonitorTests_{Guid.NewGuid():N}.db");

        public DatabaseManager Open()
        {
            return new DatabaseManager(_path);
        }

        public void Execute(string sql)
        {
            using var connection = new SqliteConnection($"Data Source={_path}");
            connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// Whether a text is anywhere in the file, stored or left behind.
        /// </summary>
        public bool Holds(string text)
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.Latin1);
            return reader.ReadToEnd().Contains(text, StringComparison.Ordinal);
        }

        public void Dispose()
        {
            // Closed connections are kept open in a pool, which locks the file.
            // Only this database's pool: clearing them all collides with the tests running at the same time
            using (var connection = new SqliteConnection($"Data Source={_path}"))
                SqliteConnection.ClearPool(connection);

            // A command that was not disposed keeps the file open until it is collected
            GC.Collect();
            GC.WaitForPendingFinalizers();

            File.Delete(_path);
        }
    }
}
