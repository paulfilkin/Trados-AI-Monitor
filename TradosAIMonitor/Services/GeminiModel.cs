using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Finds the Gemini model that answered a call.
    /// </summary>
    public static class GeminiModel
    {
        // Google lists its models with this in front of their names, and the prices are stored without it
        private const string Prefix = "models/";

        /// <summary>
        /// The model named in the response, because Google answers a call to a retired model with another one and charges for that.
        /// The one in the request when the response names none.
        /// </summary>
        /// <param name="responses">The response, or the events of a streamed one.</param>
        public static string Of(string requested, IEnumerable<string> responses)
        {
            requested = WithoutPrefix(requested);
            var answered = responses.Select(NameIn).LastOrDefault(name => name != null);

            // A version of the requested model, such as gemini-3.8-flash-001, has the price of that model
            return answered == null || Regex.IsMatch(answered, $@"^{Regex.Escape(requested)}-\d[\d-]*$") ? requested : answered;
        }

        private static string? NameIn(string json)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String
                && model.GetString() is { Length: > 0 } name ? WithoutPrefix(name) : null;
        }

        private static string WithoutPrefix(string name)
        {
            return name.StartsWith(Prefix, StringComparison.Ordinal) ? name.Substring(Prefix.Length) : name;
        }
    }
}
