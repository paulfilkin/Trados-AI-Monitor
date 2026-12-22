using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using Titanium.Web.Proxy;
using TradosAIMonitor.Proxy;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class CallingProgramTests
    {
        [Theory]
        [InlineData("SDLTradosStudio", true)]
        [InlineData("sdltradosstudio", true)]
        [InlineData("SDLTradosStudioHelper", false)]
        [InlineData("TradosAIMonitor", false)]
        [InlineData("claude", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Only_Studio_is_recorded(string? name, bool expected)
        {
            Assert.Equal(expected, CallingProgram.IsTradosStudio(name));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(int.MaxValue)]
        public void A_process_that_is_not_there_has_no_name(int processId)
        {
            Assert.Null(CallingProgram.NameOf(processId));
        }

        // .NET opens an IPv6 socket that also speaks IPv4 unless it is told otherwise
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task The_program_that_connects_to_the_proxy_is_found(bool dualMode)
        {
            using var target = new TcpListener(IPAddress.Loopback, 0);
            target.Start();

            using var certificate = CreateCertificate();
            var endPoint = TradosProxyServer.CreateEndPoint(0);

            // With a certificate of its own the library doesn't install one on this computer
            endPoint.GenericCertificate = certificate;

            var found = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endPoint.BeforeTunnelConnectRequest += (_, e) =>
            {
                e.DecryptSsl = false;
                found.TrySetResult(CallingProgram.NameFor(e));
                return Task.CompletedTask;
            };

            using var proxy = new ProxyServer();
            proxy.AddEndPoint(endPoint);
            proxy.Start(changeSystemProxySettings: false);

            try
            {
                using var client = dualMode
                    ? new Socket(SocketType.Stream, ProtocolType.Tcp)
                    : new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                await client.ConnectAsync(IPAddress.Loopback, endPoint.Port);

                var address = $"127.0.0.1:{((IPEndPoint)target.LocalEndpoint).Port}";
                await client.SendAsync(Encoding.ASCII.GetBytes($"CONNECT {address} HTTP/1.1\r\nHost: {address}\r\n\r\n"));

                using var current = Process.GetCurrentProcess();
                Assert.Equal(current.ProcessName, await found.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            finally
            {
                proxy.Stop();
            }
        }

        private static X509Certificate2 CreateCertificate()
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        }
    }
}
