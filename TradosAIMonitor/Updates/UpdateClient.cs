using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TradosAIMonitor.Updates
{
    /// <summary>
    /// Asks the website for a newer version, downloads its installer and verifies it.
    /// The signature is what protects the user if somebody takes over the website: the key for signing is never on it.
    /// </summary>
    public sealed class UpdateClient
    {
        private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(20);
        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

        private readonly HttpClient _http;
        private readonly Uri _endpoint;
        private readonly string _product;
        private readonly IReadOnlyDictionary<string, string> _publicKeys;

        public UpdateClient(string endpoint, string product, IReadOnlyDictionary<string, string> publicKeys, Version current, HttpMessageHandler? handler = null)
        {
            _endpoint = new Uri(endpoint);
            if (!IsSecure(_endpoint))
                throw new ArgumentException("The address for updates has to use HTTPS", nameof(endpoint));

            _product = product;
            _publicKeys = publicKeys;
            Current = new Version(current.Major, current.Minor, Math.Max(current.Build, 0));

            _http = new HttpClient(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = TimeSpan.FromMinutes(10) };
            // The application and its version, and nothing about the user
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TradosAIMonitor", Current.ToString()));
        }

        public static UpdateClient Default { get; } = new(
            UpdateConfig.Endpoint, UpdateConfig.Product, UpdateConfig.PublicKeys, typeof(UpdateClient).Assembly.GetName().Version!);

        /// <summary>
        /// The version that is running.
        /// </summary>
        public Version Current { get; }

        /// <summary>
        /// The newest release when it is newer than the running version, or else null.
        /// </summary>
        public async Task<UpdateRelease?> FindNewerAsync(CancellationToken cancellation = default)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(CheckTimeout);

            try
            {
                using var response = await _http.GetAsync($"{_endpoint}?channel={UpdateRelease.StableChannel}&current={Current}", timeout.Token);
                // Nothing is published
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                if (!response.IsSuccessStatusCode)
                    throw new UpdateException(UpdateProblem.Answer, $"The status is {(int)response.StatusCode}");

                var release = JsonSerializer.Deserialize<UpdateRelease>(await response.Content.ReadAsStringAsync(timeout.Token), Json);
                if (release is not { Size: > 0, Sha256.Length: 64, Signature.Length: > 0, KeyId.Length: > 0 })
                    throw new UpdateException(UpdateProblem.Answer, "The answer is not complete");
                if (release.Product != _product)
                    throw new UpdateException(UpdateProblem.Answer, "The answer is about another product");

                // A trial version is not for everybody. The website should not offer one here
                if (release.ReleaseChannel != UpdateRelease.StableChannel || release.Number is not { } number || number <= Current)
                    return null;

                CheckDownloadAddress(release);
                return release;
            }
            catch (JsonException ex)
            {
                throw new UpdateException(UpdateProblem.Answer, "The answer can't be read", ex);
            }
            catch (Exception ex) when (IsConnectionError(ex, cancellation))
            {
                throw new UpdateException(UpdateProblem.Connection, ex.Message, ex);
            }
        }

        /// <summary>
        /// Downloads the installer and returns its path, only when it is the file that the publisher signed. Otherwise the file is deleted.
        /// </summary>
        public async Task<string> DownloadAsync(UpdateRelease release, string folder, IProgress<double>? progress = null, CancellationToken cancellation = default)
        {
            CheckDownloadAddress(release);
            if (release.Number is not { } number)
                throw new UpdateException(UpdateProblem.Answer, "The version is not one");

            // The website's own name for the file is not signed, so it is not used
            var path = Path.Combine(folder, $"TradosAIMonitorSetup-{number}.exe");
            try
            {
                Directory.CreateDirectory(folder);
                await SaveAsync(release, path, progress, cancellation);
                Verify(path, release);
                return path;
            }
            catch (Exception ex)
            {
                TryDelete(path);

                if (IsConnectionError(ex, cancellation))
                    throw new UpdateException(UpdateProblem.Connection, ex.Message, ex);
                if (ex is IOException or UnauthorizedAccessException)
                    throw new UpdateException(UpdateProblem.File, ex.Message, ex);
                throw;
            }
        }

        private async Task SaveAsync(UpdateRelease release, string path, IProgress<double>? progress, CancellationToken cancellation)
        {
            using var response = await _http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellation);
            if (!response.IsSuccessStatusCode)
                throw new UpdateException(UpdateProblem.Answer, $"The status of the download is {(int)response.StatusCode}");

            await using var source = await response.Content.ReadAsStreamAsync(cancellation);
            await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long saved = 0;
            int read;
            while ((read = await ReadAsync(source, buffer, cancellation)) > 0)
            {
                saved += read;
                // A longer file is a wrong one, and could fill the disk
                if (saved > release.Size)
                    throw new UpdateException(UpdateProblem.NotGenuine, "The file is too long");

                await target.WriteAsync(buffer.AsMemory(0, read), cancellation);
                progress?.Report((double)saved / release.Size);
            }
        }

        // A connection that breaks here is an IOException, the same as a disk that is full
        private static async Task<int> ReadAsync(Stream source, byte[] buffer, CancellationToken cancellation)
        {
            try
            {
                return await source.ReadAsync(buffer, cancellation);
            }
            catch (IOException ex)
            {
                throw new UpdateException(UpdateProblem.Connection, ex.Message, ex);
            }
        }

        /// <summary>
        /// Throws unless the size, the checksum and the signature are all those of the release.
        /// </summary>
        public void Verify(string path, UpdateRelease release)
        {
            using var file = File.OpenRead(path);
            if (file.Length != release.Size)
                throw new UpdateException(UpdateProblem.NotGenuine, "The size is wrong");
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(file)), release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException(UpdateProblem.NotGenuine, "The checksum is wrong");
            if (!_publicKeys.TryGetValue(release.KeyId, out var publicKey))
                throw new UpdateException(UpdateProblem.NotGenuine, "The key is not known");

            try
            {
                using var key = ECDsa.Create();
                key.ImportFromPem(publicKey);
                // The product is this one, whatever the answer says
                var text = Encoding.UTF8.GetBytes((release with { Product = _product }).SignedText);
                if (key.VerifyData(text, Convert.FromBase64String(release.Signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                    return;
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
            {
                throw new UpdateException(UpdateProblem.NotGenuine, "The signature can't be read", ex);
            }

            throw new UpdateException(UpdateProblem.NotGenuine, "The signature is wrong");
        }

        /// <summary>
        /// Deletes the installers of earlier updates.
        /// </summary>
        public static void DeleteDownloads(string folder)
        {
            if (!Directory.Exists(folder))
                return;

            foreach (var file in Directory.GetFiles(folder, "TradosAIMonitorSetup-*.exe"))
                TryDelete(file);
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It is deleted at the next start
            }
        }

        // The installer comes from the same website as the answer
        private void CheckDownloadAddress(UpdateRelease release)
        {
            if (!Uri.TryCreate(release.DownloadUrl, UriKind.Absolute, out var address)
                || address.Scheme != _endpoint.Scheme || address.Port != _endpoint.Port
                || !string.Equals(address.Host, _endpoint.Host, StringComparison.OrdinalIgnoreCase))
            {
                throw new UpdateException(UpdateProblem.Answer, "The download is on another website");
            }
        }

        // HTTP only for a stand-in website on this computer, for testing
        private static bool IsSecure(Uri address)
        {
            return address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp && address.IsLoopback;
        }

        // The end of the time allowed looks the same as the user cancelling
        private static bool IsConnectionError(Exception ex, CancellationToken cancellation)
        {
            return ex is HttpRequestException || ex is OperationCanceledException && !cancellation.IsCancellationRequested;
        }
    }
}
