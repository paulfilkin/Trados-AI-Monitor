using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// What Explain is told about a call beyond the numbers that are stored with it, read from its request and response.
    /// </summary>
    public static class CallFacts
    {
        /// <summary>
        /// The completion tokens that went on thinking. Null when the response does not say.
        /// </summary>
        public static int? ThinkingTokensOf(string? responseText)
        {
            if (string.IsNullOrEmpty(responseText))
                return null;

            // In a streamed response the final counts come last
            var parts = ChatCompletion.IsStream(responseText) ? ChatCompletion.EventsOf(responseText).Reverse() : new[] { responseText };
            return parts.Select(ReadThinkingTokens).FirstOrDefault(tokens => tokens != null);
        }

        private static int? ReadThinkingTokens(string json)
        {
            if (Parse(json) is not { ValueKind: JsonValueKind.Object } root)
                return null;

            // The events of OpenAI's Responses have the response inside them
            if (root.TryGetProperty("response", out var response) && response.ValueKind == JsonValueKind.Object)
                root = response;

            if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return null;

            // OpenAI's names for them, then Anthropic's
            var reported = NumberIn(usage, "completion_tokens_details", "reasoning_tokens") ?? NumberIn(usage, "output_tokens_details", "reasoning_tokens")
                ?? NumberIn(usage, "output_tokens_details", "thinking_tokens");
            if (reported != null)
                return reported;

            // Google counts them only in the total
            return NumberOf(usage, "total_tokens") - NumberOf(usage, "prompt_tokens") - NumberOf(usage, "completion_tokens") is > 0 and var rest ? rest : null;
        }

        /// <summary>
        /// The length of each part of the request, such as "system: 1,200 characters, user: 80 characters".
        /// </summary>
        public static string RequestPartsOf(string? requestText)
        {
            if (Parse(requestText) is not { ValueKind: JsonValueKind.Object } root)
                return "unknown";

            var parts = new List<string>();
            // Anthropic's own format has the instructions outside the messages
            if (root.TryGetProperty("system", out var system))
                parts.Add(PartText("system", system));

            // So has OpenAI's Responses, with an input that can be a text or a list of messages
            if (root.TryGetProperty("instructions", out var instructions) && instructions.ValueKind == JsonValueKind.String)
                parts.Add(PartText("instructions", instructions));

            if (!root.TryGetProperty("messages", out var messages) && root.TryGetProperty("input", out messages) && messages.ValueKind == JsonValueKind.String)
                parts.Add(PartText("input", messages));

            if (messages.ValueKind == JsonValueKind.Array)
            {
                parts.AddRange(messages.EnumerateArray()
                    .Where(message => message.ValueKind == JsonValueKind.Object && message.TryGetProperty("content", out _))
                    .Select(message => PartText(message.TryGetProperty("role", out var role) && role.ValueKind == JsonValueKind.String ? role.GetString()! : "message", message.GetProperty("content"))));
            }

            return parts.Count == 0 ? "unknown" : string.Join(", ", parts);
        }

        /// <summary>
        /// How the provider caches prompts. There are no numbers, because the shortest prompt that is cached depends on the model and changes.
        /// </summary>
        public static string CachingRuleOf(string providerId, string? requestText)
        {
            if (providerId == Provider.Anthropic.Id)
            {
                var asked = Parse(requestText) is { } root && HasProperty(root, "cache_control");
                return "Anthropic caches a prompt only when the request asks for it, and only when the prompt is long enough for the model. "
                    + (asked ? "This request asked for it." : "This request did not ask for it.");
            }

            return $"{Provider.NameOf(providerId)} caches prompts automatically, but only when the prompt is long enough for the model and the start of it was sent before, a short time ago.";
        }

        private static string PartText(string name, JsonElement content)
        {
            var length = content.ValueKind switch
            {
                JsonValueKind.String => content.GetString()!.Length,
                // A list of parts, which can be text, pictures or files
                JsonValueKind.Array => content.EnumerateArray()
                    .Where(part => part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    .Sum(part => part.GetProperty("text").GetString()!.Length),
                _ => 0
            };

            return string.Create(CultureInfo.InvariantCulture, $"{name}: {length:N0} characters");
        }

        private static bool HasProperty(JsonElement element, string name)
        {
            return element.ValueKind switch
            {
                JsonValueKind.Object => element.EnumerateObject().Any(property => property.Name == name || HasProperty(property.Value, name)),
                JsonValueKind.Array => element.EnumerateArray().Any(item => HasProperty(item, name)),
                _ => false
            };
        }

        private static JsonElement? Parse(string? json)
        {
            try
            {
                return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<JsonElement>(json);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static int? NumberIn(JsonElement element, string group, string name)
        {
            return element.TryGetProperty(group, out var details) && details.ValueKind == JsonValueKind.Object
                && details.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;
        }

        private static int? NumberOf(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;
        }
    }
}
