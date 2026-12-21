using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Titanium.Web.Proxy;
using Titanium.Web.Proxy.EventArguments;
using Titanium.Web.Proxy.Http;
using Titanium.Web.Proxy.Models;
using TradosAIMonitor.Data;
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
            _pricingManager = new PricingManager();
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
            _explicitEndPoint = new ExplicitProxyEndPoint(
                System.Net.IPAddress.Any,
                Port,
                true
            );

            // Control which domains get SSL decryption - attach BEFORE adding endpoint
            _explicitEndPoint.BeforeTunnelConnectRequest += OnBeforeTunnelConnect;

            LogManager.Info("Adding endpoint to proxy");
            _proxyServer.AddEndPoint(_explicitEndPoint);
            LogManager.Info("Starting proxy server");
            _proxyServer.Start();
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
            SetSystemProxy(Port, bypassList);
            // CRITICAL: Wait for proxy settings to propagate through Windows
            LogManager.Info("Waiting for proxy settings to propagate");
            System.Threading.Thread.Sleep(2000);
            LogManager.Info("Proxy settings propagated");
            IsRunning = true;
            LogManager.Info("TradosProxyServer started successfully");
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

        public void Stop()
        {
            LogManager.Info($"TradosProxyServer.Stop() called - IsRunning={IsRunning}, _proxyServer={(_proxyServer != null ? "exists" : "null")}");

            if (!IsRunning || _proxyServer == null)
            {
                LogManager.Info("Stop: Already stopped or proxy is null, returning");
                return;
            }

            LogManager.Info("Stop: Restoring original proxy state");
            // Restore original proxy state instead of just clearing
            RestoreOriginalProxyState();

            LogManager.Info("Stop: Detaching event handlers");
            _proxyServer.BeforeRequest -= OnRequest;
            _proxyServer.BeforeResponse -= OnResponse;

            LogManager.Info("Stop: Stopping proxy server");
            _proxyServer.Stop();

            LogManager.Info("Stop: Disposing proxy server");
            _proxyServer.Dispose();
            _proxyServer = null;
            _explicitEndPoint = null;
            IsRunning = false;

            LogManager.Info("TradosProxyServer.Stop() completed");
        }

        private static void SetSystemProxy(int port, string bypassList)
        {
            try
            {
                LogManager.Info($"SetSystemProxy called with bypass list: {bypassList}");

                // Set Internet Settings (for IE/Edge/some apps)
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
                    true);

                if (key != null)
                {
                    key.SetValue("ProxyEnable", 1);
                    key.SetValue("ProxyServer", $"127.0.0.1:{port}");

                    // Set bypass list - domains in this list will NOT go through the proxy
                    if (!string.IsNullOrWhiteSpace(bypassList))
                    {
                        key.SetValue("ProxyOverride", bypassList);
                        LogManager.Info($"ProxyOverride set to: {bypassList}");
                    }

                    LogManager.Info("Internet Settings proxy set");
                }

                // Set WinHTTP proxy with elevation
                // Note: WinHTTP bypass list uses slightly different format but accepts the same basic patterns
                var bypassArg = string.IsNullOrWhiteSpace(bypassList) ? "" : $" bypass-list=\"{bypassList}\"";
                var processInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "netsh",
                    Arguments = $"winhttp set proxy 127.0.0.1:{port}{bypassArg}",
                    UseShellExecute = true,  // Required for Verb = "runas"
                    CreateNoWindow = true,
                    Verb = "runas"  // Triggers UAC prompt
                };

                LogManager.Info($"Executing elevated: netsh {processInfo.Arguments}");

                using var process = System.Diagnostics.Process.Start(processInfo);
                process?.WaitForExit();

                LogManager.Info($"netsh completed");

                // Notify Windows of proxy change
                ProxySnapshot.BroadcastProxyChanges();
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error setting system proxy");
            }
        }

        /// <summary>
        /// Restores the original proxy state that was captured at Start().
        /// </summary>
        public void RestoreOriginalProxyState()
        {
            try
            {
                if (_originalProxyState != null)
                {
                    LogManager.Info("Restoring original proxy state from snapshot");
                    if (ProxySnapshot.RestoreState(_originalProxyState))
                        LogonCleanup.Remove();
                }
                else
                {
                    LogManager.Info("No snapshot available, clearing proxy");
                    ClearSystemProxy();
                }
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error restoring proxy state");
            }
        }

        /// <summary>
        /// Legacy method - clears proxy settings entirely.
        /// Only used as fallback if no snapshot exists.
        /// </summary>
        public static void ClearSystemProxy()
        {
            try
            {
                // Clear Internet Settings
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
                    true);

                if (key != null)
                {
                    key.SetValue("ProxyEnable", 0);
                    key.SetValue("ProxyServer", "");
                    key.SetValue("ProxyOverride", "");
                }

                // Clear WinHTTP proxy
                var processInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "netsh",
                    Arguments = "winhttp reset proxy",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    Verb = "runas"
                };

                using var process = System.Diagnostics.Process.Start(processInfo);
                process?.WaitForExit();

                ProxySnapshot.BroadcastProxyChanges();
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error clearing system proxy");
            }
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
                    string requestBody = await e.GetRequestBodyAsString();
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
                    string responseBody = await e.GetResponseBodyAsString();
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
                double cost = _pricingManager.CalculateCost(model, promptTokens, completionTokens, cachedTokens);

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

                LogManager.Info($"Logged to database - Tokens: {totalTokens}, Cost: ${cost:F4}");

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