using System;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using TradosAIMonitor.Services;

namespace TradosAIMonitor
{
    public class ExplanationResult
    {
        public string Text { get; set; } = "";
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens { get; set; }
        public double Cost { get; set; }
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

        public OpenAIExplainer(string apiKey, string model)
        {
            _apiKey = apiKey;
            _model = model;
            _dbManager = new Data.DatabaseManager();
        }

        public async Task<ExplanationResult> ExplainTokenUsageAsync(
            string promptTemplate,
            string model,
            int promptTokens,
            int cachedTokens,
            int completionTokens,
            int totalTokens,
            double inputRate,
            double cachedRate,
            double outputRate,
            string? requestJson,
            string? responseJson)
        {
            try
            {
                LogManager.Info("ExplainTokenUsageAsync: Starting");
                LogManager.Info($"Model: {model}, Prompt: {promptTokens}, Cached: {cachedTokens}, Completion: {completionTokens}, Total: {totalTokens}");
                LogManager.Info($"Rates - Input: {inputRate}, Cached: {cachedRate}, Output: {outputRate}");

                // Extract excerpts from JSON
                var requestExcerpt = ExtractExcerpt(requestJson, 500);
                var responseExcerpt = ExtractExcerpt(responseJson, 500);

                // Replace tokens in prompt template
                var prompt = promptTemplate
                    .Replace("{model}", model)
                    .Replace("{promptTokens}", promptTokens.ToString())
                    .Replace("{cachedTokens}", cachedTokens.ToString())
                    .Replace("{completionTokens}", completionTokens.ToString())
                    .Replace("{totalTokens}", totalTokens.ToString())
                    .Replace("{inputRate}", inputRate.ToString("F3", CultureInfo.InvariantCulture))
                    .Replace("{cachedRate}", cachedRate.ToString("F3", CultureInfo.InvariantCulture))
                    .Replace("{outputRate}", outputRate.ToString("F3", CultureInfo.InvariantCulture))
                    .Replace("{requestExcerpt}", requestExcerpt)
                    .Replace("{responseExcerpt}", responseExcerpt);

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
                        Text = $"Error: OpenAI API returned {response.StatusCode}\n\n{errorContent}"
                    };
                }

                var responseJson2 = await response.Content.ReadAsStringAsync();
                LogManager.Info($"ExplainTokenUsageAsync: Response JSON length: {responseJson2.Length}");
                LogManager.Info($"ExplainTokenUsageAsync: Response JSON: {responseJson2}");

                var jsonDoc = JsonDocument.Parse(responseJson2);

                // Extract content
                string explanationText = "No explanation returned";
                if (jsonDoc.RootElement.TryGetProperty("choices", out var choices) &&
                    choices.GetArrayLength() > 0 &&
                    choices[0].TryGetProperty("message", out var message) &&
                    message.TryGetProperty("content", out var contentProp))
                {
                    explanationText = contentProp.GetString() ?? "No explanation returned";
                }

                // Extract usage info
                int apiPromptTokens = 0;
                int apiCompletionTokens = 0;
                int apiTotalTokens = 0;

                if (jsonDoc.RootElement.TryGetProperty("usage", out var usage))
                {
                    if (usage.TryGetProperty("prompt_tokens", out var pt))
                        apiPromptTokens = pt.GetInt32();
                    if (usage.TryGetProperty("completion_tokens", out var ct))
                        apiCompletionTokens = ct.GetInt32();
                    if (usage.TryGetProperty("total_tokens", out var tt))
                        apiTotalTokens = tt.GetInt32();
                }

                // Calculate cost using actual model pricing
                double apiCost = 0;
                var pricing = _dbManager.GetPricing(_model);
                if (pricing != null)
                {
                    apiCost = (apiPromptTokens * pricing.InputPrice / 1_000_000.0) +
                              (apiCompletionTokens * pricing.OutputPrice / 1_000_000.0);
                }
                else
                {
                    // Fallback to GPT-4o rates if model not found
                    apiCost = (apiPromptTokens * 2.50 / 1_000_000.0) +
                              (apiCompletionTokens * 10.00 / 1_000_000.0);
                }

                LogManager.Info("ExplainTokenUsageAsync: Success");
                LogManager.Info($"ExplainTokenUsageAsync: Extracted content length: {explanationText.Length}");

                return new ExplanationResult
                {
                    Text = explanationText,
                    PromptTokens = apiPromptTokens,
                    CompletionTokens = apiCompletionTokens,
                    TotalTokens = apiTotalTokens,
                    Cost = apiCost
                };
            }
            catch (JsonException jsonEx)
            {
                LogManager.Info($"ExplainTokenUsageAsync: JSON Error: {jsonEx.Message}");
                return new ExplanationResult
                {
                    Text = $"Error: Failed to parse OpenAI response\n\n{jsonEx.Message}"
                };
            }
            catch (TaskCanceledException tcEx)
            {
                LogManager.Info($"ExplainTokenUsageAsync: Timeout: {tcEx.Message}");
                return new ExplanationResult
                {
                    Text = $"Error: Request timed out\n\n{tcEx.Message}"
                };
            }
            catch (HttpRequestException httpEx)
            {
                LogManager.Info($"ExplainTokenUsageAsync: HTTP Error: {httpEx.Message}");
                return new ExplanationResult
                {
                    Text = $"Error: Network error\n\n{httpEx.Message}"
                };
            }
            catch (Exception ex)
            {
                LogManager.Info($"ExplainTokenUsageAsync: Exception: {ex.Message}");
                LogManager.Info($"Stack trace: {ex.StackTrace}");
                return new ExplanationResult
                {
                    Text = $"Error calling OpenAI API:\n\n{ex.Message}\n\nStack trace:\n{ex.StackTrace}"
                };
            }
        }

        private string ExtractExcerpt(string? json, int maxLength)
        {
            if (string.IsNullOrEmpty(json))
                return "[No data]";

            if (json.Length <= maxLength)
                return json;

            return json.Substring(0, maxLength) + "...";
        }
    }
}