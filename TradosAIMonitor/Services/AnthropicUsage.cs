using System;
using System.Collections.Generic;
using System.Text.Json;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Reads what a call used from a response in Anthropic's Messages format.
    /// </summary>
    public static class AnthropicUsage
    {
        /// <summary>
        /// Reads a whole response. Null when it has no usage, as when the call was refused.
        /// </summary>
        public static TokenUsage? Read(string json)
        {
            var fields = new Dictionary<string, JsonElement>();
            AddUsage(fields, JsonSerializer.Deserialize<JsonElement>(json));

            return fields.Count == 0 ? null : ToTokenUsage(fields);
        }

        /// <summary>
        /// Reads the events of a streamed response. Null when the stream ended before it reported its output.
        /// </summary>
        public static TokenUsage? ReadStreamed(IEnumerable<string> events)
        {
            var fields = new Dictionary<string, JsonElement>();
            bool isComplete = false;

            // The first event has the input. The last ones have the final counts, but only of what changed
            foreach (var json in events)
            {
                var root = JsonSerializer.Deserialize<JsonElement>(json);
                switch (TextOf(root, "type"))
                {
                    case "message_start" when root.TryGetProperty("message", out var message):
                        AddUsage(fields, message);
                        break;
                    case "message_delta":
                        isComplete |= AddUsage(fields, root);
                        break;
                }
            }

            return isComplete ? ToTokenUsage(fields) : null;
        }

        private static bool AddUsage(Dictionary<string, JsonElement> fields, JsonElement parent)
        {
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return false;

            foreach (var field in usage.EnumerateObject())
            {
                if (field.Value.ValueKind != JsonValueKind.Null)
                    fields[field.Name] = field.Value;
            }

            return true;
        }

        private static TokenUsage ToTokenUsage(Dictionary<string, JsonElement> fields)
        {
            int cached = NumberOf(fields, "cache_read_input_tokens");
            int written = NumberOf(fields, "cache_creation_input_tokens");
            int output = NumberOf(fields, "output_tokens");

            // Anthropic leaves the cached tokens out of the input tokens. Here the prompt tokens are all of them, as with the other providers
            int prompt = NumberOf(fields, "input_tokens") + cached + written;

            return new TokenUsage(prompt, cached, output, prompt + output, written, RatesOf(fields));
        }

        // Names whatever changes the price, so that a call with rates that are not known gets no cost.
        // Anthropic's "fast" is not OpenAI's, which is another name for the priority tier
        private static string? RatesOf(Dictionary<string, JsonElement> fields)
        {
            var tier = TextOf(fields, "service_tier");
            var names = new List<string>();

            if (tier is not (null or "standard"))
                names.Add(tier);
            if (TextOf(fields, "speed") is { } speed and not "standard")
                names.Add(speed + "-mode");
            // Older models have no choice of region
            if (TextOf(fields, "inference_geo") is { } region and not ("" or "global" or "not_available"))
                names.Add(region + "-only");
            if (NumberIn(fields, "cache_creation", "ephemeral_1h_input_tokens") > 0)
                names.Add("1h-cache");
            // Each search has a price of its own
            if (NumberIn(fields, "server_tool_use", "web_search_requests") > 0)
                names.Add("web-search");

            return names.Count == 0 ? tier : string.Join("+", names);
        }

        private static int NumberOf(Dictionary<string, JsonElement> fields, string name)
        {
            return fields.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
        }

        private static int NumberIn(Dictionary<string, JsonElement> fields, string group, string name)
        {
            return fields.TryGetValue(group, out var element) && element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
        }

        private static string? TextOf(Dictionary<string, JsonElement> fields, string name)
        {
            return fields.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        private static string? TextOf(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
    }
}
