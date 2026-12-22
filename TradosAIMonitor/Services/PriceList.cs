using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TradosAIMonitor.Data;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// A model the user has called whose price would change. Current is null when it has none now.
    /// </summary>
    public record PriceChange(string ApiModelId, ModelPrice? Current, ModelPrice New);

    /// <summary>
    /// The LiteLLM price list: https://github.com/BerriAI/litellm, MIT licence.
    /// </summary>
    public static class PriceList
    {
        public const string SourceName = "LiteLLM";

        private const string Address = "https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.json";

        private static readonly HttpClient Client = new()
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = 50_000_000
        };

        /// <summary>
        /// Downloads the list. The request carries nothing about the user.
        /// </summary>
        public static Task<string> DownloadAsync()
        {
            return Client.GetStringAsync(Address);
        }

        /// <summary>
        /// Reads the models whose calls the application records. Throws InvalidDataException if any of them has a price that cannot be used.
        /// </summary>
        public static List<ModelPrice> Read(string json, DateTime date)
        {
            var prices = new Dictionary<string, ModelPrice>();

            try
            {
                using var document = JsonDocument.Parse(json);
                foreach (var entry in document.RootElement.EnumerateObject())
                {
                    if (IsRecorded(entry) && ReadPrice(entry, date) is { } price)
                        prices[price.ApiModelId] = price;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                throw new InvalidDataException("The price list is not in the expected format", ex);
            }

            if (prices.Count == 0)
                throw new InvalidDataException("The price list has no OpenAI models");

            // The price of a name without a date is also used for its dated names
            return prices.Values
                .Where(price => !(prices.TryGetValue(WithoutDate(price.ApiModelId), out var undated)
                                  && undated != price
                                  && undated with { ApiModelId = price.ApiModelId } == price))
                .OrderBy(price => price.ApiModelId, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// Removes the date from the end of a model name such as gpt-5.5-2026-04-23.
        /// </summary>
        public static string WithoutDate(string apiModelId)
        {
            return Regex.Replace(apiModelId, @"-\d{4}-\d{2}-\d{2}$", "");
        }

        /// <summary>
        /// Lists the models in use whose price would change with a new list. The user's own prices never do.
        /// </summary>
        public static List<PriceChange> Compare(PriceBook prices, IEnumerable<ModelPrice> list, IEnumerable<CalledModel> called)
        {
            var updated = prices.With(list);

            return called
                .Select(model => (
                    model.ApiModelId,
                    Current: prices.Find(model.ProviderId, model.ApiModelId),
                    New: updated.Find(model.ProviderId, model.ApiModelId)))
                .Where(model => model.New != null && (model.Current == null || !model.Current.CostsTheSameAs(model.New)))
                .Select(model => new PriceChange(model.ApiModelId, model.Current, model.New!))
                .OrderBy(change => change.ApiModelId, StringComparer.Ordinal)
                .ToList();
        }

        private static bool IsRecorded(JsonProperty entry)
        {
            return entry.Value.ValueKind == JsonValueKind.Object
                && TextOf(entry.Value, "litellm_provider") == "openai"
                && TextOf(entry.Value, "mode") == "chat"
                // Another way of naming a model, or the price of the user's own fine-tuned model
                && !entry.Name.Contains('/')
                && !entry.Name.StartsWith("ft:", StringComparison.Ordinal)
                // Audio has prices of its own, which the calculation does not cover
                && !entry.Value.TryGetProperty("input_cost_per_audio_token", out _)
                && !entry.Value.TryGetProperty("output_cost_per_audio_token", out _);
        }

        private static string? TextOf(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        private static ModelPrice? ReadPrice(JsonProperty entry, DateTime date)
        {
            var input = PerMillion(entry, "input_cost_per_token");
            var output = PerMillion(entry, "output_cost_per_token");
            if (input is null or 0 || output is null or 0)
                return null; // The list has no price for it

            return new ModelPrice(
                Provider.OpenAI.Id, entry.Name, input.Value, PerMillion(entry, "cache_read_input_token_cost"), output.Value, SourceName, date, false);
        }

        private static double? PerMillion(JsonProperty entry, string name)
        {
            if (!entry.Value.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
                return null;

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var perToken)
                // A larger price means the list is not in dollars per token any more
                || !(perToken >= 0 && perToken * 1_000_000 <= PriceText.Highest))
                throw new InvalidDataException($"The price list has a price for '{entry.Name}' that cannot be used");

            // The list has values such as 2.4999999999999998e-06
            return Math.Round(perToken * 1_000_000, 6);
        }
    }
}
