using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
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
        private ProxySnapshot.ProxyState? _originalProxyState;

        public bool IsRunning { get; private set; }
        public int Port { get; private set; } = 8888;

        public event EventHandler<ApiCallLoggedEventArgs>? ApiCallLogged;

        public TradosProxyServer(DatabaseManager dbManager)
        {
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
            _proxyServer = new ProxyServer();
            LogManager.Info("Ensuring root certificate");
            // Enable certificate generation and installation
            _proxyServer.CertificateManager.EnsureRootCertificate();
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
            LogManager.Info($"Using proxy bypass list: {bypassList}");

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
        /// Listens on this computer only, so that other devices on the network cannot use the proxy.
        /// </summary>
        public static ExplicitProxyEndPoint CreateEndPoint(int port)
        {
            return new ExplicitProxyEndPoint(IPAddress.Loopback, port, true);
        }

        // Controls which HTTPS connections should be decrypted/intercepted.
        // Only OpenAI API calls need SSL decryption - everything else passes through.
        // This prevents certificate issues with other applications (TMS, etc.)
        private Task OnBeforeTunnelConnect(object sender, TunnelConnectSessionEventArgs e)
        {
            try
            {
                string hostname = e.HttpClient.Request.RequestUri.Host;

                // Only decrypt SSL for OpenAI domains
                if (hostname.Contains("api.openai.com"))
                {
                    LogManager.Info($"SSL interception enabled for: {hostname}");
                    e.DecryptSsl = true;  // Intercept and decrypt this connection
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
            LogManager.Info($"SetSystemProxy called with bypass list: {bypassList}");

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
                LogManager.Info($"ProxyOverride set to: {bypassList}");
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
                LogManager.Info($"OnRequest ANY: {e.HttpClient.Request.RequestUri.Host} {e.HttpClient.Request.RequestUri.AbsolutePath}");

                // Only intercept OpenAI API calls
                if (!e.HttpClient.Request.RequestUri.Host.Contains("api.openai.com"))
                    return;

                LogManager.Info($"OnRequest: OPENAI REQUEST DETECTED!");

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
                // Debug: Log all OpenAI requests
                if (e.HttpClient.Request.RequestUri.Host.Contains("api.openai.com"))
                {
                    LogManager.Info($"OpenAI Request: {e.HttpClient.Request.RequestUri.AbsolutePath}");
                }

                // Only process OpenAI API calls
                if (!e.HttpClient.Request.RequestUri.Host.Contains("api.openai.com"))
                    return;

                // Only process chat completion endpoints
                if (!e.HttpClient.Request.RequestUri.AbsolutePath.Contains("/chat/completions"))
                {
                    LogManager.Info($"Skipping non-completion endpoint: {e.HttpClient.Request.RequestUri.AbsolutePath}");
                    return;
                }

                LogManager.Info("Processing chat completion");

                if (e.HttpClient.Response.HasBody)
                {
                    string responseBody = MessageText.Decode(await e.GetResponseBody(), e.HttpClient.Response.ContentType);
                    string requestBody = e.UserData as string ?? "";

                    await ProcessOpenAICall(requestBody, responseBody);
                }
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error in OnResponse");
                LogManager.Error(ex, "Stack trace");
            }
        }

        private async Task ProcessOpenAICall(string requestJson, string responseJson)
        {
            try
            {
                LogManager.Info("ProcessOpenAICall started");

                // Parse request
                var requestDoc = JsonDocument.Parse(requestJson);
                var requestRoot = requestDoc.RootElement;

                string model = requestRoot.GetProperty("model").GetString() ?? "unknown";

                LogManager.Info($"Model: {model}");

                // Get a summary of the request (first message content)
                string requestSummary = "N/A";
                if (requestRoot.TryGetProperty("messages", out var messages) &&
                    messages.GetArrayLength() > 0)
                {
                    var firstMessage = messages.EnumerateArray().First();
                    if (firstMessage.TryGetProperty("content", out var content))
                    {
                        string fullContent = content.GetString() ?? "";
                        requestSummary = fullContent.Length > 100
                            ? fullContent.Substring(0, 100) + "..."
                            : fullContent;
                    }
                }

                // Parse response
                var responseDoc = JsonDocument.Parse(responseJson);
                var responseRoot = responseDoc.RootElement;

                // Extract usage data
                int promptTokens = 0;
                int completionTokens = 0;
                int totalTokens = 0;
                int cachedTokens = 0;

                if (responseRoot.TryGetProperty("usage", out var usage))
                {
                    if (usage.TryGetProperty("prompt_tokens", out var pt))
                        promptTokens = pt.GetInt32();

                    if (usage.TryGetProperty("completion_tokens", out var ct))
                        completionTokens = ct.GetInt32();

                    if (usage.TryGetProperty("total_tokens", out var tt))
                        totalTokens = tt.GetInt32();

                    // Extract cached tokens from prompt_tokens_details
                    if (usage.TryGetProperty("prompt_tokens_details", out var promptDetails))
                    {
                        if (promptDetails.TryGetProperty("cached_tokens", out var cached))
                            cachedTokens = cached.GetInt32();
                    }
                }

                // Calculate cost (passing cached tokens for proper pricing)
                double? cost = _pricingManager.CalculateCost(model, promptTokens, completionTokens, cachedTokens);

                // Create API call data
                var apiCallData = new ApiCallData
                {
                    Timestamp = DateTime.Now,
                    Model = model,
                    PromptTokens = promptTokens,
                    CachedTokens = cachedTokens,
                    CompletionTokens = completionTokens,
                    TotalTokens = totalTokens,
                    Cost = cost,
                    RequestSummary = requestSummary,
                    FullRequest = requestJson,
                    FullResponse = responseJson
                };

                // Log to database
                await Task.Run(() => _dbManager.LogApiCall(apiCallData));

                LogManager.Info($"Logged to database - Tokens: {totalTokens}, Cost: {(cost.HasValue ? $"${cost:F4}" : "no price")}");

                // Raise event for UI update
                ApiCallLogged?.Invoke(this, new ApiCallLoggedEventArgs(apiCallData));

                LogManager.Info("Event raised for UI");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error processing OpenAI call");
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