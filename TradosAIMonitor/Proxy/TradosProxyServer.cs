using Microsoft.Win32;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using Titanium.Web.Proxy;
using Titanium.Web.Proxy.EventArguments;
using Titanium.Web.Proxy.Http;
using Titanium.Web.Proxy.Models;
using TradosAIMonitor.Data;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;

namespace TradosAIMonitor.Proxy
{
    public class TradosProxyServer
    {
        private ProxyServer? _proxyServer;
        private ExplicitProxyEndPoint? _explicitEndPoint;
        private readonly DatabaseManager _dbManager;
        private readonly PricingManager _pricingManager;
        private readonly X509Certificate2 _certificate;
        private ProxySnapshot.ProxyState? _originalProxyState;

        // Other programs that called a provider, so that each is logged once and not at every connection
        private readonly ConcurrentDictionary<string, bool> _otherPrograms = new();

        public bool IsRunning { get; private set; }
        public int Port { get; private set; } = 8888;

        public event EventHandler<ApiCallLoggedEventArgs>? ApiCallLogged;

        public TradosProxyServer(DatabaseManager dbManager, X509Certificate2 certificate)
        {
            _certificate = certificate;
            _dbManager = dbManager;
            _pricingManager = new PricingManager(dbManager);
        }

        public void Start()
        {
            LogManager.Info("TradosProxyServer.Start() called");
            if (IsRunning)
            {
                LogManager.Info("Already running, returning");
                return;
            }
            // CRITICAL: Take snapshot of original proxy state BEFORE changing anything
            LogManager.Info("Taking proxy snapshot");
            _originalProxyState = ProxySnapshot.TakeSnapshot();
            LogManager.Info("Creating ProxyServer instance");
            _proxyServer = CreateProxyServer(_certificate);
            LogManager.Info("Checking that Windows accepts the certificate");
            // Trados Studio's calls would fail without this, so it comes before any change to the proxy settings
            if (!IsAccepted(_proxyServer))
            {
                _proxyServer.Dispose();
                _proxyServer = null;
                throw new InvalidOperationException(Strings.Certificate_NotTrustedError);
            }
            LogManager.Info($"Creating explicit endpoint on port {Port}");
            _explicitEndPoint = CreateEndPoint(Port);

            // Control which domains get SSL decryption - attach BEFORE adding endpoint
            _explicitEndPoint.BeforeTunnelConnectRequest += OnBeforeTunnelConnect;

            LogManager.Info("Adding endpoint to proxy");
            _proxyServer.AddEndPoint(_explicitEndPoint);
            LogManager.Info("Starting proxy server");
            try
            {
                // By default the library first removes a Windows proxy that points at this port,
                // which may belong to the program that is using it
                _proxyServer.Start(changeSystemProxySettings: false);
            }
            catch (Exception ex) when (ex.InnerException is SocketException)
            {
                LogManager.Error(ex, $"Port {Port} could not be opened");
                ShutDownProxyServer(_proxyServer);
                throw new InvalidOperationException(Strings.Main_PortInUseError, ex);
            }
            LogManager.Info("Attaching event handlers");
            // Handle requests before sending to server
            _proxyServer.BeforeRequest += OnRequest;
            // Handle responses from server
            _proxyServer.BeforeResponse += OnResponse;

            LogManager.Info("Setting system proxy");
            // Get bypass list from settings
            var settings = _dbManager.GetAppSettings();
            var bypassList = settings.ProxyBypassList;
            LogManager.Info($"Proxy bypass list: {LogText.IsSet(bypassList)}");

            // Registered first, so a power cut at any point after this is covered
            LogonCleanup.Register();

            // Set Windows system proxy with bypass list
            try
            {
                SetSystemProxy(Port, bypassList);
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error setting system proxy");

                // Some of the settings may have been written before the failure
                RestoreOriginalProxyState();
                ShutDownProxyServer(_proxyServer);
                throw new InvalidOperationException(Strings.Main_ProxySetError, ex);
            }
            // CRITICAL: Wait for proxy settings to propagate through Windows
            LogManager.Info("Waiting for proxy settings to propagate");
            System.Threading.Thread.Sleep(2000);
            LogManager.Info("Proxy settings propagated");
            IsRunning = true;
            LogManager.Info("TradosProxyServer started successfully");
        }

        /// <summary>
        /// A proxy server that signs with the application's own certificate. The library neither saves it nor adds it to Windows' trusted ones.
        /// </summary>
        public static ProxyServer CreateProxyServer(X509Certificate2 certificate)
        {
            var proxyServer = new ProxyServer(userTrustRootCertificate: false);

            // The certificate is limited to the providers' hosts, and one for *.openai.com would be outside that
            proxyServer.CertificateManager.DisableWildCardCertificates = true;
            proxyServer.CertificateManager.RootCertificate = certificate;
            return proxyServer;
        }

        /// <summary>
        /// Whether Windows accepts what the proxy will show Trados Studio, for every provider.
        /// </summary>
        /// <param name="trustOnly">For tests: the one certificate to trust, instead of those that Windows trusts.</param>
        public static bool IsAccepted(ProxyServer proxyServer, X509Certificate2? trustOnly = null)
        {
            foreach (var provider in Provider.All)
            {
                // On another thread, because the library would wait for this one.
                // Not disposed, because the library keeps it and shows it to Trados Studio
                var certificate = Task.Run(() => proxyServer.CertificateManager.CreateServerCertificate(provider.Host)).GetAwaiter().GetResult();
                using var chain = new X509Chain();
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                if (trustOnly != null)
                {
                    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    chain.ChainPolicy.CustomTrustStore.Add(trustOnly);
                }

                if (certificate == null || !chain.Build(certificate))
                {
                    LogManager.Warn($"The certificate for {provider.Host} is not accepted: {string.Join(", ", chain.ChainStatus.Select(status => status.Status))}");
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Listens on this computer only, so that other devices on the network cannot use the proxy.
        /// </summary>
        public static ExplicitProxyEndPoint CreateEndPoint(int port)
        {
            return new ExplicitProxyEndPoint(IPAddress.Loopback, port, true);
        }

        // Controls which HTTPS connections should be decrypted/intercepted.
        // Only Trados Studio's calls to the providers in Provider.cs need SSL decryption - everything else passes through.
        // This prevents certificate issues with other applications (TMS, etc.)
        private Task OnBeforeTunnelConnect(object sender, TunnelConnectSessionEventArgs e)
        {
            try
            {
                string hostname = e.HttpClient.Request.RequestUri.Host;

                // Only decrypt SSL for the providers' hosts
                if (Provider.ForHost(hostname) != null)
                {
                    // Other programs on the computer use the same services, and their calls are not ours to read
                    var program = CallingProgram.NameFor(e);
                    e.DecryptSsl = CallingProgram.IsTradosStudio(program);

                    if (e.DecryptSsl)
                        LogManager.Info($"SSL interception enabled for: {hostname}");
                    else if (program == null)
                        LogManager.Warn($"The program calling {hostname} could not be identified, so the connection is not decrypted");
                    else if (_otherPrograms.TryAdd(program, true))
                        LogManager.Info($"Calls to a provider from {program} are not decrypted, because it is not Trados Studio");
                }
                else
                {
                    // Don't log pass-through - happens constantly and slows everything down
                    e.DecryptSsl = false; // Pass through without decryption
                }
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error in OnBeforeTunnelConnect");
                // Default to not decrypting on error
                e.DecryptSsl = false;
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// Returns false if the user's own proxy settings could not be restored.
        /// </summary>
        public bool Stop()
        {
            LogManager.Info($"TradosProxyServer.Stop() called - IsRunning={IsRunning}, _proxyServer={(_proxyServer != null ? "exists" : "null")}");

            if (!IsRunning || _proxyServer == null)
            {
                LogManager.Info("Stop: Already stopped or proxy is null, returning");
                return true;
            }

            LogManager.Info("Stop: Restoring original proxy state");
            // Restore original proxy state instead of just clearing
            var restored = RestoreOriginalProxyState();

            ShutDownProxyServer(_proxyServer);
            IsRunning = false;

            LogManager.Info("TradosProxyServer.Stop() completed");
            return restored;
        }

        private void ShutDownProxyServer(ProxyServer proxyServer)
        {
            LogManager.Info("Stop: Detaching event handlers");
            proxyServer.BeforeRequest -= OnRequest;
            proxyServer.BeforeResponse -= OnResponse;

            LogManager.Info("Stop: Stopping proxy server");
            proxyServer.Stop();

            LogManager.Info("Stop: Disposing proxy server");
            proxyServer.Dispose();
            _proxyServer = null;
            _explicitEndPoint = null;
        }

        // Throws if the settings cannot be written, so that Start never reports success without them
        private static void SetSystemProxy(int port, string bypassList)
        {
            // Set Internet Settings (for IE/Edge/some apps)
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
                true) ?? throw new InvalidOperationException("The Internet Settings registry key was not found");

            key.SetValue("ProxyEnable", 1);
            key.SetValue("ProxyServer", $"127.0.0.1:{port}");

            // Set bypass list - domains in this list will NOT go through the proxy
            if (!string.IsNullOrWhiteSpace(bypassList))
            {
                key.SetValue("ProxyOverride", bypassList);
                LogManager.Info("ProxyOverride set to the bypass list");
            }

            LogManager.Info("Internet Settings proxy set");

            // Notify Windows of proxy change
            ProxySnapshot.BroadcastProxyChanges();
        }

        /// <summary>
        /// Restores the original proxy state that was captured at Start(). Returns false if it could not.
        /// </summary>
        private bool RestoreOriginalProxyState()
        {
            // Start() takes the snapshot before it changes anything, so there is always one to restore
            LogManager.Info("Restoring original proxy state from snapshot");
            if (_originalProxyState == null || !ProxySnapshot.RestoreState(_originalProxyState))
                return false;

            LogonCleanup.Remove();
            return true;
        }

        private async Task OnRequest(object sender, SessionEventArgs e)
        {
            try
            {
                // Only intercept calls to a provider. Other addresses are the user's own business and stay out of the log
                if (Provider.ForHost(e.HttpClient.Request.RequestUri.Host) is not { } provider)
                    return;

                LogManager.Info($"OnRequest: request to {provider.Name} {e.HttpClient.Request.RequestUri.AbsolutePath}");

                // Read and store request body for later processing
                if (e.HttpClient.Request.HasBody)
                {
                    string requestBody = MessageText.Decode(await e.GetRequestBody(), e.HttpClient.Request.ContentType);
                    e.UserData = requestBody;
                }
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error in OnRequest");
            }
        }

        private async Task OnResponse(object sender, SessionEventArgs e)
        {
            try
            {
                // Only process calls to a provider
                if (Provider.ForHost(e.HttpClient.Request.RequestUri.Host) is not { } provider)
                    return;

                // Debug: Log all requests to a provider
                LogManager.Info($"{provider.Name} request: {e.HttpClient.Request.RequestUri.AbsolutePath}");

                // Only process the calls that use tokens
                if (provider.FormatOf(e.HttpClient.Request.RequestUri.AbsolutePath) is not { } format)
                {
                    LogManager.Info($"Skipping non-completion endpoint: {e.HttpClient.Request.RequestUri.AbsolutePath}");
                    return;
                }

                LogManager.Info($"Processing a call in the {format} format");

                int statusCode = e.HttpClient.Response.StatusCode;

                // A refusal can come without a body
                if (e.HttpClient.Response.HasBody || Refusal.IsRefusal(statusCode))
                {
                    string responseBody = e.HttpClient.Response.HasBody
                        ? MessageText.Decode(await e.GetResponseBody(), e.HttpClient.Response.ContentType)
                        : "";
                    string requestBody = e.UserData as string ?? "";

                    await ProcessCall(provider, format, requestBody, responseBody, statusCode);
                }
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error in OnResponse");
                LogManager.Error(ex, "Stack trace");
            }
        }

        /// <summary>
        /// Reads a call, with its cost. Null when it is not to be recorded.
        /// </summary>
        public static ApiCallData? ReadCall(PricingManager pricingManager, Provider provider, CallFormat format, string requestJson, string responseJson, int statusCode)
        {
            bool isRefused = Refusal.IsRefusal(statusCode);
            var call = isRefused ? ChatCompletion.ReadRefused(requestJson, format) : ChatCompletion.Read(requestJson, responseJson, format);

            LogManager.Info($"Model: {call.Model}");

            if (call.Usage == null)
            {
                // Recording it would show it as costing nothing
                LogManager.Warn($"A streamed or background call to '{call.Model}' did not report its usage, so it is not recorded");
                return null;
            }

            bool hasFailed = !isRefused && Refusal.HasFailed(format, call.Usage, responseJson);

            // Calculate cost (from all of the usage: cached tokens, cache writes and the tier have prices of their own)
            double? cost = pricingManager.CalculateCost(provider.Id, call.Model, call.Usage);

            // Create API call data
            return new ApiCallData
            {
                Timestamp = DateTime.Now,
                ProviderId = provider.Id,
                Model = call.Model,
                PromptTokens = call.Usage.PromptTokens,
                CachedTokens = call.Usage.CachedTokens,
                CacheWriteTokens = call.Usage.CacheWriteTokens,
                ServiceTier = call.Usage.ServiceTier,
                CompletionTokens = call.Usage.CompletionTokens,
                TotalTokens = call.Usage.TotalTokens,
                Cost = cost,
                IsRefused = isRefused || hasFailed,
                // The status of one that failed says that it was accepted
                StatusCode = hasFailed ? null : statusCode,
                RequestSummary = call.RequestSummary,
                FullRequest = requestJson,
                FullResponse = responseJson
            };
        }

        private async Task ProcessCall(Provider provider, CallFormat format, string requestJson, string responseJson, int statusCode)
        {
            try
            {
                LogManager.Info("ProcessCall started");

                if (ReadCall(_pricingManager, provider, format, requestJson, responseJson, statusCode) is not { } apiCallData)
                    return;

                // Log to database
                await Task.Run(() => _dbManager.LogApiCall(apiCallData));

                // The reason for a refusal stays out of the log: it can hold part of the key
                LogManager.Info(apiCallData.IsRefused
                    ? $"Logged to database - Refused or failed with status {statusCode}"
                    : $"Logged to database - Tokens: {apiCallData.TotalTokens}, Cost: {(apiCallData.Cost.HasValue ? $"${apiCallData.Cost:F4}" : "no price")}");

                // Raise event for UI update
                ApiCallLogged?.Invoke(this, new ApiCallLoggedEventArgs(apiCallData));

                LogManager.Info("Event raised for UI");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, $"Error processing a call to {provider.Name}");
            }
        }
    }

    public class ApiCallLoggedEventArgs : EventArgs
    {
        public ApiCallData CallData { get; }

        public ApiCallLoggedEventArgs(ApiCallData callData)
        {
            CallData = callData;
        }
    }
}