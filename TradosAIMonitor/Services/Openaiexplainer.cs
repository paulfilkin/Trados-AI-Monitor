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

    public class OpenAIExplainer
    {
        private readonly string _apiKey;
        private readonly string _model;
        private readonly Data.DatabaseManager _dbManager;
        private static readonly HttpClient _httpClient;

        static OpenAIExplainer()
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(60)
            };
        }

        public OpenAIExplainer(string apiKey, string model, Data.DatabaseManager dbManager)
        {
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
                LogManager.Info($"Rates - Input: {RateText(rates?.InputPrice)}, Cached: {RateText(rates?.CachedInputPrice)}, Cache write: {RateText(rates?.CacheWritePrice)}, Output: {RateText(rates?.OutputPrice)}");

                var prompt = BuildPrompt(promptTemplate, call, rates);

                LogManager.Info("ExplainTokenUsageAsync: Prompt built");

                // Build OpenAI API request
                var requestBody = new
                {
                    model = _model,
                    messages = new[]
                    {
                        new { role = "user", content = prompt }
                    },
                    max_completion_tokens = 4000  // Increased for reasoning models
                };

                var json = JsonSerializer.Serialize(requestBody);
                LogManager.Info($"ExplainTokenUsageAsync: Request JSON length: {json.Length}");

                var content = new StringContent(json, Encoding.UTF8, "application/json");

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {_apiKey}");

                LogManager.Info("ExplainTokenUsageAsync: Sending request");

                var response = await _httpClient.PostAsync("https://api.openai.com/v1/chat/completions", content);

                LogManager.Info($"ExplainTokenUsageAsync: Response received: {response.StatusCode}");

                if (!response.IsSuccessStatusCode)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    return new ExplanationResult
                    {
                        Text = string.Format(Strings.Explanation_ApiError, (int)response.StatusCode, errorContent)
                    };
                }

                var responseJson2 = await response.Content.ReadAsStringAsync();
                LogManager.Info($"ExplainTokenUsageAsync: Response JSON length: {responseJson2.Length}");

                var jsonDoc = JsonDocument.Parse(responseJson2);

                // Extract content
                string explanationText = Strings.Explanation_Empty;
                if (jsonDoc.RootElement.TryGetProperty("choices", out var choices) &&
                    choices.GetArrayLength() > 0 &&
                    choices[0].TryGetProperty("message", out var message) &&
                    message.TryGetProperty("content", out var contentProp))
                {
                    explanationText = contentProp.GetString() ?? Strings.Explanation_Empty;
                }

                // Calculate cost using actual model pricing
                var ownCall = ReadCall(_dbManager, json, responseJson2);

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
                    Text = string.Format(Strings.Explanation_Unreadable, jsonEx.Message)
                };
            }
            catch (TaskCanceledException tcEx)
            {
                LogManager.Info($"ExplainTokenUsageAsync: Timeout: {tcEx.Message}");
                return new ExplanationResult
                {
                    Text = string.Format(Strings.Explanation_Timeout, tcEx.Message)
                };
            }
            catch (HttpRequestException httpEx)
            {
                LogManager.Info($"ExplainTokenUsageAsync: HTTP Error: {httpEx.Message}");
                return new ExplanationResult
                {
                    Text = string.Format(Strings.Explanation_NetworkError, httpEx.Message)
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
        /// Reads the explanation's own call, with its cost. The proxy records only Trados Studio's calls, so this one is recorded here.
        /// </summary>
        public static Data.ApiCallData ReadCall(Data.DatabaseManager dbManager, string requestJson, string responseJson)
        {
            var completion = ChatCompletion.Read(requestJson, responseJson);
            var usage = completion.Usage ?? new TokenUsage(0, 0, 0, 0);

            return new Data.ApiCallData
            {
                Timestamp = DateTime.Now,
                ProviderId = Provider.OpenAI.Id,
                Model = completion.Model,
                PromptTokens = usage.PromptTokens,
                CachedTokens = usage.CachedTokens,
                CacheWriteTokens = usage.CacheWriteTokens,
                ServiceTier = usage.ServiceTier,
                CompletionTokens = usage.CompletionTokens,
                TotalTokens = usage.TotalTokens,
                Cost = new PricingManager(dbManager).CalculateCost(Provider.OpenAI.Id, completion.Model, usage),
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

        /// <summary>
        /// Fills in the user's prompt template with a call and the rates it was charged at. Rates is null when they are not known.
        /// </summary>
        public static string BuildPrompt(string promptTemplate, Data.ApiCallData call, TokenRates? rates)
        {
            // Without a price of their own, cached tokens are charged at the input price
            var prompt = promptTemplate
                .Replace("{model}", call.Model)
                .Replace("{promptTokens}", call.PromptTokens.ToString())
                .Replace("{cachedTokens}", call.CachedTokens.ToString())
                .Replace("{completionTokens}", call.CompletionTokens.ToString())
                .Replace("{totalTokens}", call.TotalTokens.ToString())
                .Replace("{inputRate}", RateText(rates?.InputPrice))
                .Replace("{cachedRate}", RateText(rates?.CachedInputPrice ?? rates?.InputPrice))
                .Replace("{outputRate}", RateText(rates?.OutputPrice))
                .Replace("{requestExcerpt}", ExtractExcerpt(call.FullRequest, 500))
                .Replace("{responseExcerpt}", ExtractExcerpt(call.FullResponse, 500));

            // Few calls have these, and a template the user wrote does not ask for them
            if (call.CacheWriteTokens > 0)
                prompt += $"\n\nOf the prompt tokens, {call.CacheWriteTokens} were written to the cache, at ${RateText(rates?.CacheWritePrice ?? rates?.InputPrice)} per million tokens in place of the input rate.";

            if (ServiceTier.RatesOf(call.ServiceTier) != ServiceTier.Standard)
                prompt += $"\n\nThe call was processed in the '{call.ServiceTier}' service tier. The rates above are the ones for that tier.";

            return prompt;
        }

        private static string RateText(double? rate)
        {
            return rate.HasValue ? PriceText.Format(rate) : "unknown";
        }

        private static string ExtractExcerpt(string? json, int maxLength)
        {
            if (string.IsNullOrEmpty(json))
                return "[No data]";

            if (json.Length <= maxLength)
                return json;

            return json.Substring(0, maxLength) + "...";
        }
    }
}