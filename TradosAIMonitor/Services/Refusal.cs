using System.Linq;
using System.Text.Json;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Reads why a provider refused a call. The reason never goes in the log, because it can hold part of the user's key.
    /// </summary>
    public static class Refusal
    {
        public static bool IsRefusal(int statusCode) => statusCode >= 400;

        /// <summary>
        /// Whether OpenAI accepted a call and then failed to answer it. Its status is 200, and only the response says so.
        /// </summary>
        public static bool HasFailed(CallFormat format, TokenUsage? usage, string responseText)
        {
            // One that used tokens before it failed is charged for them
            return format == CallFormat.Responses && usage is { TotalTokens: 0 } && IsError(responseText);
        }

        /// <summary>
        /// The provider's own words. Null when the response has no error in it, as when it is empty or a web page.
        /// </summary>
        public static string? ReasonIn(string? responseText)
        {
            if (ErrorIn(responseText) is not { } error)
                return null;

            if (error.ValueKind == JsonValueKind.String)
                return error.GetString();

            // Without a message, the name of the error is better than nothing
            return new[] { "message", "status", "type", "code" }
                .Select(name => TextOf(error, name))
                .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
        }

        /// <summary>
        /// The HTTP status that the error itself names, which only Google's does. Null when it names none.
        /// </summary>
        public static int? StatusIn(string? responseText)
        {
            return ErrorIn(responseText) is { ValueKind: JsonValueKind.Object } error
                && error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number
                && code.TryGetInt32(out var status) && IsRefusal(status) ? status : null;
        }

        /// <summary>
        /// Whether the response is an error and nothing else.
        /// </summary>
        public static bool IsError(string? responseText) => ErrorIn(responseText) != null;

        private static JsonElement? ErrorIn(string? responseText)
        {
            if (string.IsNullOrWhiteSpace(responseText))
                return null;

            JsonElement root;
            try
            {
                // The event that ends a streamed response from OpenAI when it failed has the whole response in it
                if (ChatCompletion.IsStream(responseText))
                {
                    root = ChatCompletion.EventsOf(responseText)
                        .Select(json => JsonSerializer.Deserialize<JsonElement>(json))
                        .Where(item => TextOf(item, "type") == "response.failed")
                        .Select(item => item.TryGetProperty("response", out var response) ? response : default)
                        .LastOrDefault();
                }
                else
                {
                    root = JsonSerializer.Deserialize<JsonElement>(responseText);
                }
            }
            catch (JsonException)
            {
                return null;
            }

            // Google puts its error in a list
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                root = root[0];

            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error)
                && error.ValueKind is JsonValueKind.Object or JsonValueKind.String ? error : null;
        }

        private static string? TextOf(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
    }
}
