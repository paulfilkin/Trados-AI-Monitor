using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;

namespace TradosAIMonitor
{
    public class ExplanationResult
    {
        public string Text { get; set; } = "";
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens { get; set; }

        /// <summary>
        /// Null when the model that wrote the explanation has no price.
        /// </summary>
        public double? Cost { get; set; } = 0.0;

        /// <summary>
        /// The explanation's own call as it was recorded. Null when there was no answer, or it could not be saved.
        /// </summary>
        public Data.ApiCallData? RecordedCall { get; set; }
    }

    /// <summary>
    /// Asks the AI that the user chose to explain a call.
    /// </summary>
    public class CallExplainer
    {
        private readonly Provider _provider;
        private readonly string _apiKey;
        private readonly string _model;
        private readonly Data.DatabaseManager _dbManager;
        private static readonly HttpClient _httpClient;

        static CallExplainer()
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(120)
            };
        }

        public CallExplainer(Provider provider, string apiKey, string model, Data.DatabaseManager dbManager)
        {
            _provider = provider;
            _apiKey = apiKey;
            _model = model;
            _dbManager = dbManager;
        }

        public async Task<ExplanationResult> ExplainTokenUsageAsync(
            string promptTemplate,
            Data.ApiCallData call,
            TokenRates? rates)
        {
            try
            {
                LogManager.Info("ExplainTokenUsageAsync: Starting");
                LogManager.Info($"Model: {call.Model}, Prompt: {call.PromptTokens}, Cached: {call.CachedTokens}, Cache write: {call.CacheWriteTokens}, Completion: {call.CompletionTokens}, Total: {call.TotalTokens}, Tier: {call.ServiceTier}");
                LogManager.Info($"Rates - Input: {ExplainPrompt.RateText(rates?.InputPrice)}, Cached: {ExplainPrompt.RateText(rates?.CachedInputPrice)}, Cache write: {ExplainPrompt.RateText(rates?.CacheWritePrice)}, Output: {ExplainPrompt.RateText(rates?.OutputPrice)}");

                var prompt = ExplainPrompt.Build(promptTemplate, call, rates);

                LogManager.Info("ExplainTokenUsageAsync: Prompt built");

                using var request = CreateRequest(_provider, _apiKey, _model, prompt);
                var json = await request.Content!.ReadAsStringAsync();
                LogManager.Info($"ExplainTokenUsageAsync: Request JSON length: {json.Length}");

                LogManager.Info($"ExplainTokenUsageAsync: Sending request to {_provider.Name}");

                var response = await _httpClient.SendAsync(request);

                LogManager.Info($"ExplainTokenUsageAsync: Response received: {response.StatusCode}");

                if (!response.IsSuccessStatusCode)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    return new ExplanationResult
                    {
                        Text = string.Format(Strings.Explanation_ApiError, _provider.Name, (int)response.StatusCode, errorContent)
                    };
                }

                var responseJson2 = await response.Content.ReadAsStringAsync();
                LogManager.Info($"ExplainTokenUsageAsync: Response JSON length: {responseJson2.Length}");

                var jsonDoc = JsonDocument.Parse(responseJson2);

                // Extract content
                string explanationText = string.Format(Strings.Explanation_Empty, _provider.Name);
                if (jsonDoc.RootElement.TryGetProperty("choices", out var choices) &&
                    choices.GetArrayLength() > 0 &&
                    choices[0].TryGetProperty("message", out var message) &&
                    message.TryGetProperty("content", out var contentProp))
                {
                    explanationText = contentProp.GetString() is { Length: > 0 } text ? text : explanationText;
                }

                // Calculate cost using actual model pricing
                var ownCall = ReadCall(_dbManager, _provider, json, responseJson2);

                LogManager.Info("ExplainTokenUsageAsync: Success");
                LogManager.Info($"ExplainTokenUsageAsync: Extracted content length: {explanationText.Length}");

                return new ExplanationResult
                {
                    Text = explanationText,
                    PromptTokens = ownCall.PromptTokens,
                    CompletionTokens = ownCall.CompletionTokens,
                    TotalTokens = ownCall.TotalTokens,
                    Cost = ownCall.Cost,
                    RecordedCall = Record(ownCall) ? ownCall : null
                };
            }
            catch (JsonException jsonEx)
            {
                LogManager.Info($"ExplainTokenUsageAsync: JSON Error: {jsonEx.Message}");
                return new ExplanationResult
                {
                    Text = string.Format(Strings.Explanation_Unreadable, _provider.Name, jsonEx.Message)
                };
            }
            catch (TaskCanceledException tcEx)
            {
                LogManager.Info($"ExplainTokenUsageAsync: Timeout: {tcEx.Message}");
                return new ExplanationResult
                {
                    Text = string.Format(Strings.Explanation_Timeout, _provider.Name, tcEx.Message)
                };
            }
            catch (HttpRequestException httpEx)
            {
                LogManager.Info($"ExplainTokenUsageAsync: HTTP Error: {httpEx.Message}");
                return new ExplanationResult
                {
                    Text = string.Format(Strings.Explanation_NetworkError, _provider.Name, httpEx.Message)
                };
            }
            catch (Exception ex)
            {
                LogManager.Info($"ExplainTokenUsageAsync: Exception: {ex.Message}");
                LogManager.Info($"Stack trace: {ex.StackTrace}");
                return new ExplanationResult
                {
                    Text = string.Format(Strings.Explanation_Error, ex.Message)
                };
            }
        }

        /// <summary>
        /// The request to a provider. All of them take the format of OpenAI's chat completions.
        /// </summary>
        public static HttpRequestMessage CreateRequest(Provider provider, string apiKey, string model, string prompt)
        {
            var requestBody = new
            {
                model,
                messages = new[]
                {
                    new { role = "user", content = prompt }
                },
                max_completion_tokens = 4000  // Increased for reasoning models
            };

            var request = new HttpRequestMessage(HttpMethod.Post, $"https://{provider.Host}{provider.ExplainPath}")
            {
                Content = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Authorization", $"Bearer {apiKey}");
            return request;
        }

        /// <summary>
        /// Reads the explanation's own call, with its cost. The proxy records only Trados Studio's calls, so this one is recorded here.
        /// </summary>
        public static Data.ApiCallData ReadCall(Data.DatabaseManager dbManager, Provider provider, string requestJson, string responseJson)
        {
            var completion = ChatCompletion.Read(requestJson, responseJson, provider.FormatOf(provider.ExplainPath)!.Value);
            var usage = completion.Usage ?? new TokenUsage(0, 0, 0, 0);

            return new Data.ApiCallData
            {
                Timestamp = DateTime.Now,
                ProviderId = provider.Id,
                Model = completion.Model,
                PromptTokens = usage.PromptTokens,
                CachedTokens = usage.CachedTokens,
                CacheWriteTokens = usage.CacheWriteTokens,
                ServiceTier = usage.ServiceTier,
                CompletionTokens = usage.CompletionTokens,
                TotalTokens = usage.TotalTokens,
                Cost = new PricingManager(dbManager).CalculateCost(provider.Id, completion.Model, usage),
                RequestSummary = completion.RequestSummary,
                FullRequest = requestJson,
                FullResponse = responseJson,
                IsExplanation = true
            };
        }

        // The user has paid for the explanation, so it is shown even if its call can't be saved
        private bool Record(Data.ApiCallData ownCall)
        {
            try
            {
                _dbManager.LogApiCall(ownCall);
                return true;
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "The explanation's own call could not be saved");
                return false;
            }
        }
    }
}
