using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// Rates that would change, of a model the user has called. Current is null when it has none now, and New when the list no longer has them.
    /// </summary>
    public record PriceChange(string ApiModelId, string Tier, int AbovePromptTokens, TokenRates? Current, TokenRates? New);

    /// <summary>
    /// The LiteLLM price list: https://github.com/BerriAI/litellm, MIT licence.
    /// </summary>
    public static class PriceList
    {
        public const string SourceName = "LiteLLM";

        private const string GeminiPrefix = "gemini/";

        private const string Address = "https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.json";

        private static readonly HttpClient Client = new()
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = 50_000_000
        };

        private static readonly Regex ExtraRateName = new(@"^input_cost_per_token(?<suffix>(_above_(?<above>\d{1,6})k_tokens)?(_(?<tier>priority|flex))?)$");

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
                    if (IsRecorded(entry, date) && ReadPrice(entry, date) is { } price)
                        prices[price.ApiModelId] = price;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                throw new InvalidDataException("The price list is not in the expected format", ex);
            }

            if (prices.Count == 0)
                throw new InvalidDataException("The price list has no models of the providers whose calls are recorded");

            // The price of a name without a date is also used for its dated names
            return prices.Values
                .Where(price => !(prices.TryGetValue(WithoutDate(price.ApiModelId), out var undated)
                                  && undated != price
                                  && undated.AllRates.SequenceEqual(price.AllRates)))
                .OrderBy(price => price.ApiModelId, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// Removes the date from the end of a model name such as gpt-5.5-2026-04-23 or claude-haiku-4-5-20251001.
        /// </summary>
        public static string WithoutDate(string apiModelId)
        {
            return Regex.Replace(apiModelId, @"-(\d{4}-\d{2}-\d{2}|\d{8})$", "");
        }

        /// <summary>
        /// Lists the rates that would change with a new list, for the models in use. The user's own prices never do.
        /// </summary>
        public static List<PriceChange> Compare(PriceBook prices, IEnumerable<ModelPrice> list, IEnumerable<CalledModel> called)
        {
            var updated = prices.With(list);

            return called
                .Select(model => (
                    model.ApiModelId,
                    Current: prices.Find(model.ProviderId, model.ApiModelId),
                    New: updated.Find(model.ProviderId, model.ApiModelId)))
                .Where(model => model.New != null)
                .OrderBy(model => model.ApiModelId, StringComparer.Ordinal)
                .SelectMany(model => Compare(model.ApiModelId, model.Current, model.New!))
                .ToList();
        }

        private static IEnumerable<PriceChange> Compare(string apiModelId, ModelPrice? current, ModelPrice updated)
        {
            var before = (current?.AllRates ?? Enumerable.Empty<TierRates>()).ToDictionary(rates => (rates.Tier, rates.AbovePromptTokens), rates => rates.Rates);
            var after = updated.AllRates.ToDictionary(rates => (rates.Tier, rates.AbovePromptTokens), rates => rates.Rates);

            return after.Keys.Union(before.Keys)
                .Select(key => new PriceChange(apiModelId, key.Tier, key.AbovePromptTokens, before.GetValueOrDefault(key), after.GetValueOrDefault(key)))
                .Where(change => change.Current != change.New);
        }

        private static bool IsRecorded(JsonProperty entry, DateTime date)
        {
            return entry.Value.ValueKind == JsonValueKind.Object
                && ProviderOf(entry) != null
                && TextOf(entry.Value, "mode") == "chat"
                // Another way of naming a model, or the price of the user's own fine-tuned model
                && !NameOf(entry).Contains('/')
                && !entry.Name.StartsWith("ft:", StringComparison.Ordinal)
                // Audio has prices of its own, which the calculation does not cover
                && !entry.Value.TryGetProperty("output_cost_per_audio_token", out _)
                && (ProviderOf(entry) == Provider.Gemini ? IsCurrentGemini(entry, date) : !entry.Value.TryGetProperty("input_cost_per_audio_token", out _));
        }

        // Gemini's text models have a price for audio too. The list also has each model a second time without the prefix.
        // Google answers calls to a retired model with another one, so the old price would be wrong
        private static bool IsCurrentGemini(JsonProperty entry, DateTime date)
        {
            return entry.Name.StartsWith(GeminiPrefix + "gemini-", StringComparison.Ordinal)
                && !(DateTime.TryParseExact(TextOf(entry.Value, "deprecation_date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var retired) && retired <= date);
        }

        private static string NameOf(JsonProperty entry)
        {
            return entry.Name.StartsWith(GeminiPrefix, StringComparison.Ordinal) ? entry.Name.Substring(GeminiPrefix.Length) : entry.Name;
        }

        // The list has the same names for the providers as Provider.Id
        private static Provider? ProviderOf(JsonProperty entry)
        {
            return Provider.All.FirstOrDefault(provider => provider.Id == TextOf(entry.Value, "litellm_provider"));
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
                ProviderOf(entry)!.Id, NameOf(entry), input.Value, PerMillion(entry, "cache_read_input_token_cost"), output.Value, SourceName, date, false)
            {
                CacheWritePrice = PerMillion(entry, "cache_creation_input_token_cost"),
                ExtraRates = ReadExtraRates(entry)
            };
        }

        // The list names them input_cost_per_token_flex, input_cost_per_token_above_272k_tokens and input_cost_per_token_above_272k_tokens_flex
        private static List<TierRates> ReadExtraRates(JsonProperty entry)
        {
            var extraRates = new List<TierRates>();

            foreach (var name in entry.Value.EnumerateObject().Select(property => ExtraRateName.Match(property.Name)).Where(name => name.Success))
            {
                var suffix = name.Groups["suffix"].Value;
                var input = PerMillion(entry, "input_cost_per_token" + suffix);
                var output = PerMillion(entry, "output_cost_per_token" + suffix);
                if (suffix.Length == 0 || input is null or 0 || output is null or 0)
                    continue;

                extraRates.Add(new TierRates(
                    name.Groups["tier"].Success ? name.Groups["tier"].Value : ServiceTier.Standard,
                    name.Groups["above"].Success ? int.Parse(name.Groups["above"].Value, CultureInfo.InvariantCulture) * 1000 : 0,
                    new TokenRates(input.Value, PerMillion(entry, "cache_read_input_token_cost" + suffix), PerMillion(entry, "cache_creation_input_token_cost" + suffix), output.Value)));
            }

            return TierRates.InOrder(extraRates);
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
