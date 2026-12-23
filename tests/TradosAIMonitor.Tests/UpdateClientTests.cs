using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TradosAIMonitor.Updates;
using Xunit;

namespace TradosAIMonitor.Tests
{
    /// <summary>
    /// The keys are made here, and nothing goes to the internet.
    /// </summary>
    public sealed class UpdateClientTests : IDisposable
    {
        private const string Product = "trados-ai-monitor";
        private const string Endpoint = "https://updates.example/latest";

        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"TradosAIMonitorTests_{Guid.NewGuid():N}");
        private readonly byte[] _installer = RandomNumberGenerator.GetBytes(200_000);

        public void Dispose()
        {
            _key.Dispose();
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
        }

        private UpdateClient Client(byte[]? answer = null, HttpStatusCode status = HttpStatusCode.OK, string product = Product, string endpoint = Endpoint, Website? website = null)
        {
            var keys = new Dictionary<string, string> { ["test"] = _key.ExportSubjectPublicKeyInfoPem() };
            return new UpdateClient(endpoint, product, keys, new Version(2, 0, 0, 0), website ?? new Website(status, answer ?? Array.Empty<byte>()));
        }

        private UpdateRelease Release(string version = "2.1.0", string channel = "stable", ECDsa? key = null)
        {
            var release = new UpdateRelease(Product, channel, version, _installer.Length, Convert.ToHexString(SHA256.HashData(_installer)).ToLowerInvariant(),
                "", "test", "https://updates.example/download/1", "- Something new");
            return release with
            {
                Signature = Convert.ToBase64String((key ?? _key).SignData(Encoding.UTF8.GetBytes(release.SignedText), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            };
        }

        private static byte[] Json(UpdateRelease release) => JsonSerializer.SerializeToUtf8Bytes(release, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        private static async Task<UpdateProblem> ProblemOf(Func<Task> action) => (await Assert.ThrowsAsync<UpdateException>(action)).Problem;

        [Theory]
        [InlineData("2.0.1", "stable", true)]
        [InlineData("2.10.0", "stable", true)]
        [InlineData("2.0.0", "stable", false)]
        [InlineData("1.3.2", "stable", false)]
        [InlineData("2.1.0-beta.1", "beta", false)]
        [InlineData("2.1.0", "beta", false)]
        [InlineData("..\\2.1.0", "stable", false)]
        public async Task Only_a_newer_stable_release_is_offered(string version, string channel, bool isOffered)
        {
            var release = await Client(Json(Release(version, channel))).FindNewerAsync();

            Assert.Equal(isOffered ? version : null, release?.Version);
        }

        [Fact]
        public async Task The_check_sends_the_application_and_its_version_only()
        {
            var website = new Website(HttpStatusCode.NotFound, Array.Empty<byte>());

            Assert.Null(await Client(website: website).FindNewerAsync());
            Assert.Equal("https://updates.example/latest?channel=stable&current=2.0.0", website.Request!.RequestUri!.AbsoluteUri);
            Assert.Equal("User-Agent: TradosAIMonitor/2.0.0", website.Request.Headers.ToString().Trim());
        }

        [Fact]
        public async Task A_wrong_answer_is_not_an_update()
        {
            var release = Release();

            Assert.Equal(UpdateProblem.Answer, await ProblemOf(() => Client(status: HttpStatusCode.InternalServerError).FindNewerAsync()));
            foreach (var answer in new[] { "<html>", "null", "[]", "{}" })
                Assert.Equal(UpdateProblem.Answer, await ProblemOf(() => Client(Encoding.UTF8.GetBytes(answer)).FindNewerAsync()));
            foreach (var wrong in new[]
            {
                release with { Product = "another" },
                release with { DownloadUrl = "https://elsewhere.example/download/1" },
                release with { DownloadUrl = "http://updates.example/download/1" },
                release with { DownloadUrl = "not an address" }
            })
            {
                Assert.Equal(UpdateProblem.Answer, await ProblemOf(() => Client(Json(wrong)).FindNewerAsync()));
            }
        }

        [Fact]
        public async Task A_website_that_can_not_be_reached_is_a_connection_problem()
        {
            var website = new Website(new HttpRequestException("No connection"));

            Assert.Equal(UpdateProblem.Connection, await ProblemOf(() => Client(website: website).FindNewerAsync()));
            Assert.Equal(UpdateProblem.Connection, await ProblemOf(() => Client(website: website).DownloadAsync(Release(), _folder)));
        }

        [Fact]
        public async Task A_genuine_installer_is_kept()
        {
            var path = await Client(_installer).DownloadAsync(Release(), _folder);

            Assert.Equal(Path.Combine(_folder, "TradosAIMonitorSetup-2.1.0.exe"), path);
            Assert.Equal(_installer, File.ReadAllBytes(path));

            UpdateClient.DeleteDownloads(_folder);
            Assert.Empty(Directory.GetFiles(_folder));
        }

        [Fact]
        public async Task An_installer_that_is_not_genuine_is_deleted()
        {
            using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var release = Release();
            var changed = (byte[])_installer.Clone();
            changed[1000] ^= 1;

            async Task IsRefused(UpdateRelease described, byte[] file, string product = Product)
            {
                Assert.Equal(UpdateProblem.NotGenuine, await ProblemOf(() => Client(file, product: product).DownloadAsync(described, _folder)));
                Assert.Empty(Directory.GetFiles(_folder));
            }

            await IsRefused(release, changed);
            await IsRefused(release, _installer[..1000]);
            await IsRefused(release, new byte[_installer.Length + 1]);
            // A website that somebody took over can describe its own file, but it can't sign it
            await IsRefused(release with { Sha256 = Convert.ToHexString(SHA256.HashData(changed)) }, changed);
            await IsRefused(Release(key: otherKey), _installer);
            await IsRefused(release with { KeyId = "unknown" }, _installer);
            await IsRefused(release with { Signature = "not a signature!" }, _installer);
            // Signed, but as something else
            await IsRefused(release with { Version = "2.2.0" }, _installer);
            await IsRefused(Release(channel: "beta") with { ReleaseChannel = "stable" }, _installer);
            await IsRefused(release, _installer, "another");
        }

        [Fact]
        public async Task A_cancelled_download_leaves_nothing_behind()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(_installer).DownloadAsync(Release(), _folder, null, cancellation.Token));
            Assert.Empty(Directory.GetFiles(_folder));
        }

        [Fact]
        public void The_address_is_secure()
        {
            Assert.Throws<ArgumentException>(() => Client(endpoint: "http://updates.example/latest"));
            Assert.Equal("https", new Uri(UpdateConfig.Endpoint).Scheme);
            Assert.Contains($"/{UpdateConfig.Product}/", UpdateConfig.Endpoint);
        }

        [Fact]
        public void There_is_a_key_that_can_be_read()
        {
            Assert.NotEmpty(UpdateConfig.PublicKeys);
            foreach (var publicKey in UpdateConfig.PublicKeys.Values)
            {
                Assert.DoesNotContain("PRIVATE", publicKey);
                using var key = ECDsa.Create();
                key.ImportFromPem(publicKey);
                Assert.Equal(256, key.KeySize);
            }
        }

        [Fact]
        public void The_signed_text_has_the_form_of_the_publishing_tool()
        {
            var release = new UpdateRelease(Product, "stable", "2.1.0", 4096, "ABCDEF", "", "", "", null);

            Assert.Equal("multifarious-update-v1\ntrados-ai-monitor\n2.1.0\nstable\nabcdef\n4096", release.SignedText);
        }

        [Fact]
        public void The_notes_are_shown_as_plain_text()
        {
            Assert.Equal("Added\n\u2022 A price for `x`\n  \u2022 More (https://a.example/b)".Replace("`", ""),
                ReleaseNotes.ToPlainText("### Added\r\n\r\n- **A price** for `x`\r\n  * [More](https://a.example/b)\r\n".Replace("\r\n\r\n", "\r\n")));
            Assert.Equal("", ReleaseNotes.ToPlainText(null));
        }

        [Fact]
        public void The_check_is_on_until_the_user_turns_it_off()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            // As a version without updates left it
            file.Execute("ALTER TABLE AppSettings DROP COLUMN CheckForUpdates;");
            database = file.Open();

            var settings = database.GetAppSettings();
            Assert.True(settings.CheckForUpdates);

            settings.CheckForUpdates = false;
            database.SaveAppSettings(settings);
            Assert.False(file.Open().GetAppSettings().CheckForUpdates);
        }

        /// <summary>
        /// Gives the same answer to everything.
        /// </summary>
        private sealed class Website : HttpMessageHandler
        {
            private readonly HttpStatusCode _status;
            private readonly byte[] _answer = Array.Empty<byte>();
            private readonly Exception? _failure;

            public Website(HttpStatusCode status, byte[] answer)
            {
                _status = status;
                _answer = answer;
            }

            public Website(Exception failure)
            {
                _failure = failure;
            }

            public HttpRequestMessage? Request { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Request = request;
                cancellationToken.ThrowIfCancellationRequested();
                return _failure != null
                    ? Task.FromException<HttpResponseMessage>(_failure)
                    : Task.FromResult(new HttpResponseMessage(_status) { Content = new ByteArrayContent(_answer) });
            }
        }
    }
}
