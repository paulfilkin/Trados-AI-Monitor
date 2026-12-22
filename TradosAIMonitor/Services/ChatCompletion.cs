using System;
using System.Linq;
using System.Text.Json;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// What the application records from the request and the response of a chat completion.
    /// </summary>
    public record ChatCompletion(string Model, string RequestSummary, TokenUsage? Usage)
    {
        private const int SummaryLength = 100;

        /// <summary>
        /// Reads a call. Usage is null when the response was streamed and did not report it.
        /// </summary>
        public static ChatCompletion Read(string requestText, string responseText)
        {
            using var request = JsonDocument.Parse(requestText);
            var root = request.RootElement;

            return new ChatCompletion(
                root.GetProperty("model").GetString() ?? "unknown",
                SummaryOf(root),
                IsStream(responseText) ? ReadStreamedUsage(responseText) : ReadUsage(responseText) ?? new TokenUsage(0, 0, 0, 0));
        }

        // A streamed response is a list of events, one to a line: "data: {...}"
        private static bool IsStream(string responseText)
        {
            var start = responseText.AsSpan().TrimStart();
            return start.StartsWith("data:") || start.StartsWith("event:") || start.StartsWith(":");
        }

        private static TokenUsage? ReadStreamedUsage(string responseText)
        {
            // The usage comes at the end, in a part of its own
            return responseText.Split('\n')
                .Where(line => line.StartsWith("data:", StringComparison.Ordinal))
                .Select(line => line.Substring("data:".Length).Trim())
                .Where(data => data.StartsWith('{'))
                .Reverse()
                .Select(ReadUsage)
                .FirstOrDefault(usage => usage != null);
        }

        private static TokenUsage? ReadUsage(string json)
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return null;

            // Extract cached tokens from prompt_tokens_details
            int cachedTokens = usage.TryGetProperty("prompt_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object
                ? NumberOf(details, "cached_tokens")
                : 0;

            return new TokenUsage(
                NumberOf(usage, "prompt_tokens"),
                cachedTokens,
                NumberOf(usage, "completion_tokens"),
                NumberOf(usage, "total_tokens"));
        }

        private static int NumberOf(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
        }

        // Get a summary of the request (first message content)
        private static string SummaryOf(JsonElement request)
        {
            if (!request.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array ||
                messages.GetArrayLength() == 0 || !messages[0].TryGetProperty("content", out var content))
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
    }

    public record TokenUsage(int PromptTokens, int CachedTokens, int CompletionTokens, int TotalTokens);
}
