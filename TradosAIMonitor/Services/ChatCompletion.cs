using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// What the application records from the request and the response of a call.
    /// </summary>
    public record ChatCompletion(string Model, string RequestSummary, TokenUsage? Usage)
    {
        private const int SummaryLength = 100;

        /// <summary>
        /// Reads a call. Usage is null when the response did not report it, although the call was not refused.
        /// </summary>
        public static ChatCompletion Read(string requestText, string responseText, CallFormat format = CallFormat.ChatCompletions)
        {
            using var request = JsonDocument.Parse(requestText);
            var root = request.RootElement;

            var model = root.GetProperty("model").GetString() ?? "unknown";

            return new ChatCompletion(
                format == CallFormat.GoogleChatCompletions ? GeminiModel.Of(model, IsStream(responseText) ? EventsOf(responseText) : new[] { responseText }) : model,
                SummaryOf(root),
                ReadUsageOf(responseText, format));
        }

        /// <summary>
        /// Reads a call that the provider refused. It used nothing, and its response can be empty or a web page, so only the request is read.
        /// </summary>
        public static ChatCompletion ReadRefused(string requestText, CallFormat format)
        {
            using var request = JsonDocument.Parse(requestText);
            var root = request.RootElement;

            var model = root.GetProperty("model").GetString() ?? "unknown";

            return new ChatCompletion(
                format == CallFormat.GoogleChatCompletions ? GeminiModel.Of(model, Enumerable.Empty<string>()) : model,
                SummaryOf(root),
                new TokenUsage(0, 0, 0, 0));
        }

        private static TokenUsage? ReadUsageOf(string responseText, CallFormat format)
        {
            if (format == CallFormat.Responses)
                return IsStream(responseText) ? ResponsesUsage.ReadStreamed(EventsOf(responseText)) : ResponsesUsage.Read(responseText);

            if (IsStream(responseText))
                return format == CallFormat.Messages ? AnthropicUsage.ReadStreamed(EventsOf(responseText)) : ReadStreamedUsage(responseText);

            // A call that was refused has no usage
            return (format == CallFormat.Messages ? AnthropicUsage.Read(responseText) : ReadUsage(responseText)) ?? new TokenUsage(0, 0, 0, 0);
        }

        // A streamed response is a list of events, one to a line: "data: {...}"
        internal static bool IsStream(string responseText)
        {
            var start = responseText.AsSpan().TrimStart();
            return start.StartsWith("data:") || start.StartsWith("event:") || start.StartsWith(":");
        }

        private static TokenUsage? ReadStreamedUsage(string responseText)
        {
            // The usage comes at the end, in a part of its own
            return EventsOf(responseText)
                .Reverse()
                .Select(ReadUsage)
                .FirstOrDefault(usage => usage != null);
        }

        internal static IEnumerable<string> EventsOf(string responseText)
        {
            return responseText.Split('\n')
                .Where(line => line.StartsWith("data:", StringComparison.Ordinal))
                .Select(line => line.Substring("data:".Length).Trim())
                .Where(data => data.StartsWith('{'));
        }

        private static TokenUsage? ReadUsage(string json)
        {
            using var document = JsonDocument.Parse(json);
            // Google puts an error in a list
            if (document.RootElement.ValueKind == JsonValueKind.Array)
                return null;

            if (!document.RootElement.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return null;

            // Extract cached tokens from prompt_tokens_details
            var hasDetails = usage.TryGetProperty("prompt_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object;
            int cachedTokens = hasDetails ? NumberOf(details, "cached_tokens") : 0;

            // The tier that was used, which can differ from the one in the request
            var tier = document.RootElement.TryGetProperty("service_tier", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

            int promptTokens = NumberOf(usage, "prompt_tokens");
            int totalTokens = NumberOf(usage, "total_tokens");

            return new TokenUsage(
                promptTokens,
                cachedTokens,
                // Thinking tokens are charged as output. If a provider counts them only in the total, they are the rest of it
                Math.Max(NumberOf(usage, "completion_tokens"), totalTokens - promptTokens),
                totalTokens,
                hasDetails ? NumberOf(details, "cache_write_tokens") : 0,
                tier);
        }

        private static int NumberOf(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
        }

        // Get a summary of the request (first message content)
        private static string SummaryOf(JsonElement request)
        {
            if (FirstContentOf(request) is not { } content)
                return "N/A";

            var text = content.ValueKind switch
            {
                JsonValueKind.String => content.GetString() ?? "",
                // A list of parts, which can be text, pictures or files
                JsonValueKind.Array => string.Join(" ", content.EnumerateArray()
                    .Where(part => part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var partText) && partText.ValueKind == JsonValueKind.String)
                    .Select(part => part.GetProperty("text").GetString())),
                _ => ""
            };

            return text.Length > SummaryLength ? text.Substring(0, SummaryLength) + "..." : text;
        }

        private static JsonElement? FirstContentOf(JsonElement request)
        {
            // OpenAI's Responses have the instructions on their own, and an input that can be a text or a list of messages
            if (request.TryGetProperty("instructions", out var instructions) && instructions.ValueKind == JsonValueKind.String && instructions.GetString() != "")
                return instructions;

            if (!request.TryGetProperty("messages", out var messages) && !request.TryGetProperty("input", out messages))
                return null;

            if (messages.ValueKind == JsonValueKind.String)
                return messages;

            return messages.ValueKind == JsonValueKind.Array && messages.GetArrayLength() > 0 && messages[0].TryGetProperty("content", out var content) ? content : null;
        }
    }

    /// <param name="CacheWriteTokens">The prompt tokens that were written to the cache.</param>
    /// <param name="ServiceTier">The tier the call was processed in. Null when the response does not say.</param>
    public record TokenUsage(int PromptTokens, int CachedTokens, int CompletionTokens, int TotalTokens, int CacheWriteTokens = 0, string? ServiceTier = null);
}
