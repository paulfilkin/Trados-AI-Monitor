using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Reads what a call used from a response in the format of OpenAI's Responses API.
    /// </summary>
    public static class ResponsesUsage
    {
        // The tools that OpenAI runs itself and charges for beyond the tokens, by the type of their part of the output
        private static readonly Dictionary<string, string> ChargedTools = new()
        {
            ["web_search_call"] = "web-search",
            ["file_search_call"] = "file-search",
            ["code_interpreter_call"] = "code-interpreter",
            ["image_generation_call"] = "image-generation",
            ["shell_call"] = "shell"
        };

        /// <summary>
        /// Reads a whole response. All zero when the call was refused or failed. Null when the work goes on in the background, so its usage is not known yet.
        /// </summary>
        public static TokenUsage? Read(string json)
        {
            return Read(JsonSerializer.Deserialize<JsonElement>(json));
        }

        /// <summary>
        /// Reads the events of a streamed response. Null when the stream ended before the response did.
        /// </summary>
        public static TokenUsage? ReadStreamed(IEnumerable<string> events)
        {
            // The last event has the whole response. The first ones have it too, but without the usage
            return events
                .Reverse()
                .Select(json => JsonSerializer.Deserialize<JsonElement>(json))
                .Where(root => TextOf(root, "type") is "response.completed" or "response.incomplete" or "response.failed" && root.TryGetProperty("response", out _))
                .Select(root => Read(root.GetProperty("response")))
                .FirstOrDefault();
        }

        private static TokenUsage? Read(JsonElement response)
        {
            if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return TextOf(response, "status") is null or "failed" ? new TokenUsage(0, 0, 0, 0) : null;

            int input = NumberOf(usage, "input_tokens");
            int total = NumberOf(usage, "total_tokens");
            var details = PartOf(usage, "input_tokens_details");

            return new TokenUsage(
                input,
                NumberOf(details, "cached_tokens"),
                // Thinking tokens are charged as output. If they were counted only in the total, they would be the rest of it
                Math.Max(NumberOf(usage, "output_tokens"), total - input),
                total,
                NumberOf(details, "cache_write_tokens"),
                RatesOf(response, details));
        }

        // Names whatever changes the price, so that a call with rates that are not known gets no cost
        private static string? RatesOf(JsonElement response, JsonElement inputDetails)
        {
            // The tier that was used, which can differ from the one in the request
            var tier = TextOf(response, "service_tier");
            var names = new List<string>();

            if (tier != null && ServiceTier.RatesOf(tier) != ServiceTier.Standard)
                names.Add(tier);
            // Kept longer than the other cache writes, at a higher price
            if (NumberOf(PartOf(inputDetails, "cache_write_tokens_details"), "ttl_12h_tokens") > 0)
                names.Add("12h-cache");
            if (PartOf(response, "output") is { ValueKind: JsonValueKind.Array } output)
            {
                names.AddRange(output.EnumerateArray()
                    .Select(item => ChargedTools.GetValueOrDefault(TextOf(item, "type") ?? ""))
                    .OfType<string>()
                    .Distinct());
            }

            return names.Count == 0 ? tier : string.Join("+", names);
        }

        private static JsonElement PartOf(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
        }

        private static int NumberOf(JsonElement element, string name)
        {
            return PartOf(element, name) is { ValueKind: JsonValueKind.Number } value ? value.GetInt32() : 0;
        }

        private static string? TextOf(JsonElement element, string name)
        {
            return PartOf(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
        }
    }
}
