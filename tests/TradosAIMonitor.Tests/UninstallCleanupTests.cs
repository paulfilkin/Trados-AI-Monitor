using System;
using System.IO;
using System.Linq;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public sealed class UninstallCleanupTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"TradosAIMonitorTests_{Guid.NewGuid():N}");

        public void Dispose()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
        }

        private string Write(params string[] path)
        {
            var file = Path.Combine(_folder, Path.Combine(path));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "text");
            return file;
        }

        private void WriteOurs()
        {
            Write("tradosai.db");
            Write("tradosai.db-journal");
            Write("language.txt");
            Write("license.key");
            Write("certificate.dat");
            Write("logs", "TradosAIMonitor-2026-12-23.log");
            Write("logs", "archive", "TradosAIMonitor-2025-11-18.1.log");
        }

        [Fact]
        public void Everything_that_the_application_wrote_is_deleted()
        {
            WriteOurs();

            Assert.True(UninstallCleanup.DeleteData(_folder));
            Assert.False(Directory.Exists(_folder));
        }

        [Fact]
        public void Files_that_are_not_ours_stay()
        {
            WriteOurs();
            var mine = Write("my calls.xlsx");
            var note = Write("logs", "note.txt");

            Assert.True(UninstallCleanup.DeleteData(_folder));
            Assert.Equal(new[] { note, mine }, Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Order());
        }

        [Fact]
        public void A_file_in_use_is_reported_and_the_others_are_deleted()
        {
            WriteOurs();
            var database = Path.Combine(_folder, "tradosai.db");
            using (File.Open(database, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.False(UninstallCleanup.DeleteData(_folder));

            Assert.Equal(new[] { database }, Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
        }

        [Fact]
        public void A_folder_that_does_not_exist_is_no_problem()
        {
            Assert.True(UninstallCleanup.DeleteData(_folder));
        }
    }
}
