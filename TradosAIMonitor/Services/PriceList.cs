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
    /// A price from the public list, in US dollars per million tokens.
    /// </summary>
    public record ListedPrice(string ProviderId, string ApiModelId, double InputPrice, double? CachedInputPrice, double OutputPrice);

    /// <summary>
    /// A difference between the public list and the user's table. Current is null for a model the table does not have.
    /// </summary>
    public class PriceChange
    {
        public PriceChange(ModelPricingData? current, ListedPrice listed)
        {
            Current = current;
            Listed = listed;
            // A price the user has edited changes only if they choose it
            IsSelected = current is not { IsUserModified: true };
        }

        public ModelPricingData? Current { get; }
        public ListedPrice Listed { get; }
        public bool IsSelected { get; set; }
    }

    /// <summary>
    /// The LiteLLM price list: https://github.com/BerriAI/litellm, MIT licence.
    /// </summary>
    public static class PriceList
    {
        public const string SourceName = "LiteLLM";

        private const string Address = "https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.json";

        // Far above any real price. A larger one means the list is not in dollars per token any more
        private const double HighestPrice = 10_000;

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
        public static List<ListedPrice> Read(string json)
        {
            var prices = new Dictionary<string, ListedPrice>();

            try
            {
                using var document = JsonDocument.Parse(json);
                foreach (var entry in document.RootElement.EnumerateObject())
                {
                    if (IsRecorded(entry) && ReadPrice(entry) is { } price)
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
        /// Lists the models that are new or have a different price.
        /// </summary>
        public static List<PriceChange> Compare(IEnumerable<ModelPricingData> table, IEnumerable<ListedPrice> list)
        {
            var current = table.ToDictionary(pricing => (pricing.ProviderId, pricing.ApiModelId));

            return list
                .Select(listed => new PriceChange(current.GetValueOrDefault((listed.ProviderId, listed.ApiModelId)), listed))
                .Where(change => change.Current == null || !IsSamePrice(change.Current, change.Listed))
                .ToList();
        }

        private static bool IsSamePrice(ModelPricingData current, ListedPrice listed)
        {
            return IsSame(current.InputPrice, listed.InputPrice)
                && IsSame(current.CachedInputPrice, listed.CachedInputPrice)
                && IsSame(current.OutputPrice, listed.OutputPrice);
        }

        private static bool IsSame(double? first, double? second)
        {
            return first.HasValue == second.HasValue && Math.Abs((first ?? 0) - (second ?? 0)) < 0.00001;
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

        private static ListedPrice? ReadPrice(JsonProperty entry)
        {
            var input = PerMillion(entry, "input_cost_per_token");
            var output = PerMillion(entry, "output_cost_per_token");
            if (input is null or 0 || output is null or 0)
                return null; // The list has no price for it

            return new ListedPrice(Provider.OpenAI.Id, entry.Name, input.Value, PerMillion(entry, "cache_read_input_token_cost"), output.Value);
        }

        private static double? PerMillion(JsonProperty entry, string name)
        {
            if (!entry.Value.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
                return null;

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var perToken)
                || !(perToken >= 0 && perToken * 1_000_000 <= HighestPrice))
                throw new InvalidDataException($"The price list has a price for '{entry.Name}' that cannot be used");

            // The list has values such as 2.4999999999999998e-06
            return Math.Round(perToken * 1_000_000, 6);
        }
    }
}
