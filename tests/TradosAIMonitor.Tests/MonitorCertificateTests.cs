using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using TradosAIMonitor.Proxy;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    // None of these change the certificates that Windows trusts
    public sealed class MonitorCertificateTests : IDisposable
    {
        private static readonly string[] Hosts = { "api.openai.com", "api.anthropic.com", "generativelanguage.googleapis.com" };
        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"TradosAIMonitorTests_{Guid.NewGuid():N}");
        private string FilePath => Path.Combine(_folder, "certificate.dat");

        public void Dispose()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
        }

        private X509Certificate2 Load(DateTime? now = null, string[]? hosts = null) => MonitorCertificate.LoadOrCreate(FilePath, hosts ?? Hosts, now ?? DateTime.Now);

        [Fact]
        public void The_same_certificate_is_used_every_time()
        {
            using var first = Load();
            using var second = Load();

            Assert.Equal("CN=Trados AI Monitor", first.Subject);
            Assert.True(second.HasPrivateKey);
            Assert.Equal(first.Thumbprint, second.Thumbprint);
            Assert.Single(Directory.GetFiles(_folder));
        }

        [Fact]
        public void The_file_does_not_open_as_a_certificate()
        {
            using var certificate = Load();

            Assert.ThrowsAny<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(FilePath, ""));
        }

        [Fact]
        public void A_file_that_cannot_be_read_is_replaced()
        {
            using var first = Load();
            File.WriteAllText(FilePath, "damaged");
            using var second = Load();

            Assert.NotEqual(first.Thumbprint, second.Thumbprint);
            Assert.True(MonitorCertificate.IsReplacedBy(first, second));
            Assert.False(MonitorCertificate.IsReplacedBy(second, second));
        }

        [Theory]
        [InlineData(600, true)]
        [InlineData(720, false)]
        [InlineData(800, false)]
        public void The_certificate_is_renewed_in_its_last_month(int daysLater, bool isSame)
        {
            var start = new DateTime(2027, 3, 1, 12, 0, 0);
            using var first = Load(start);
            using var later = Load(start.AddDays(daysLater));

            Assert.Equal(isSame, first.Thumbprint == later.Thumbprint);
        }

        [Fact]
        public void Another_provider_needs_a_new_certificate()
        {
            using var first = Load();
            using var second = Load(hosts: new[] { "api.openai.com", "api.example.com" });

            Assert.NotEqual(first.Thumbprint, second.Thumbprint);
        }

        [Fact]
        public void What_the_proxy_signs_is_accepted_only_when_the_certificate_is_trusted()
        {
            using var certificate = Load();
            using var other = MonitorCertificate.LoadOrCreate(Path.Combine(_folder, "other.dat"), Hosts, DateTime.Now);
            using var proxy = TradosProxyServer.CreateProxyServer(certificate);

            Assert.True(TradosProxyServer.IsAccepted(proxy, trustOnly: certificate));
            Assert.False(TradosProxyServer.IsAccepted(proxy, trustOnly: other));
            Assert.False(TradosProxyServer.IsAccepted(proxy));
        }

        [Fact]
        public async Task Another_site_is_refused()
        {
            using var certificate = Load();
            using var proxy = TradosProxyServer.CreateProxyServer(certificate);
            var signed = await proxy.CertificateManager.CreateServerCertificate("www.example.com");

            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(certificate);

            Assert.False(chain.Build(signed!));
            Assert.Contains(chain.ChainStatus, status => status.Status == X509ChainStatusFlags.HasNotPermittedNameConstraint);
        }

        [Fact]
        public async Task A_program_can_connect_after_the_check()
        {
            using var certificate = Load();
            using var proxy = TradosProxyServer.CreateProxyServer(certificate);
            Assert.True(TradosProxyServer.IsAccepted(proxy, trustOnly: certificate));

            var endPoint = TradosProxyServer.CreateEndPoint(0);
            proxy.AddEndPoint(endPoint);

            // Keeps the test off the internet
            proxy.EnableTcpServerConnectionPrefetch = false;
            proxy.Start(changeSystemProxySettings: false);
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, endPoint.Port);
                var stream = client.GetStream();
                await stream.WriteAsync(Encoding.ASCII.GetBytes("CONNECT api.openai.com:443 HTTP/1.1\r\nHost: api.openai.com:443\r\n\r\n"));

                var answer = "";
                while (!answer.EndsWith("\r\n\r\n"))
                    answer += (char)stream.ReadByte();
                Assert.Contains("200", answer);

                using var secure = new SslStream(stream);
                var policy = new X509ChainPolicy { RevocationMode = X509RevocationMode.NoCheck, TrustMode = X509ChainTrustMode.CustomRootTrust };
                policy.CustomTrustStore.Add(certificate);
                await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "api.openai.com", CertificateChainPolicy = policy })
                    .WaitAsync(TimeSpan.FromSeconds(15));

                Assert.Equal("CN=Trados AI Monitor", secure.RemoteCertificate!.Issuer);
            }
            finally
            {
                proxy.Stop();
            }
        }

        [Theory]
        [InlineData("CN=Titanium Root Certificate Authority", true)]
        [InlineData("CN=Another program", false)]
        public void Only_the_proxy_librarys_certificate_is_an_earlier_one(string name, bool isEarlier)
        {
            using var earlier = CreateEarlier(name);
            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, "rootCert.pfx");
            File.WriteAllBytes(path, earlier.Export(X509ContentType.Pfx));

            Assert.Equal(isEarlier ? earlier.Thumbprint : null, TrustedCertificates.ReadEarlierThumbprint(path));

            using var current = Load();
            Assert.False(MonitorCertificate.IsReplacedBy(earlier, current));
            Assert.False(MonitorCertificate.IsOurs(earlier));
            Assert.True(MonitorCertificate.IsOurs(current));
        }

        [Fact]
        public void An_earlier_file_that_is_missing_or_damaged_names_no_certificate()
        {
            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, "rootCert.pfx");
            Assert.Null(TrustedCertificates.ReadEarlierThumbprint(path));

            File.WriteAllText(path, "damaged");
            Assert.Null(TrustedCertificates.ReadEarlierThumbprint(path));
        }

        [Fact]
        public void The_key_that_Windows_keeps_is_deleted()
        {
            using var made = CreateEarlier("CN=Trados AI Monitor test");
            var contents = made.Export(X509ContentType.Pfx);
            using var kept = X509CertificateLoader.LoadPkcs12(contents, "", X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet);
            string keyName;
            CngProvider provider;
            using (var key = (RSACng)kept.GetRSAPrivateKey()!)
            {
                keyName = key.Key.KeyName!;
                provider = key.Key.Provider!;
            }
            Assert.True(CngKey.Exists(keyName, provider));

            TrustedCertificates.DeleteKey(kept);

            Assert.False(CngKey.Exists(keyName, provider));
        }

        private static X509Certificate2 CreateEarlier(string name)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest(name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10));
        }
    }
}
