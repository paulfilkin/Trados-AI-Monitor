using System;
using System.Collections.Generic;
using System.Linq;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// The price of a provider's model, in US dollars per million tokens.
    /// </summary>
    /// <param name="CachedInputPrice">Null when cached tokens cost the same as input.</param>
    /// <param name="Source">The public list the price came from. Null for an installed price and for the user's own.</param>
    /// <param name="Date">When the price was checked, fetched or entered.</param>
    /// <param name="IsOwn">Whether the user entered the price.</param>
    public record ModelPrice(
        string ProviderId,
        string ApiModelId,
        double InputPrice,
        double? CachedInputPrice,
        double OutputPrice,
        string? Source,
        DateTime Date,
        bool IsOwn)
    {
        /// <summary>
        /// Null when tokens written to the cache cost the same as input.
        /// </summary>
        public double? CacheWritePrice { get; init; }

        /// <summary>
        /// The rates of the other tiers and of long prompts. The user's own price has none.
        /// </summary>
        public IReadOnlyList<TierRates> ExtraRates { get; init; } = Array.Empty<TierRates>();

        /// <summary>
        /// The standard rates and the extra ones.
        /// </summary>
        public IEnumerable<TierRates> AllRates =>
            ExtraRates.Prepend(new TierRates(ServiceTier.Standard, 0, new TokenRates(InputPrice, CachedInputPrice, CacheWritePrice, OutputPrice)));

        /// <summary>
        /// Finds the rates that a call was charged at. Null when they are not known.
        /// </summary>
        public TokenRates? RatesFor(TokenUsage usage)
        {
            // The user's own price is used as entered for every call
            if (IsOwn)
                return AllRates.First().Rates;

            // The length at which a prompt counts as long is the same for each tier of a model.
            // A tier with no rates for long prompts must not get those for short ones
            var above = AllRates.Where(rates => usage.PromptTokens > rates.AbovePromptTokens).Select(rates => rates.AbovePromptTokens).DefaultIfEmpty(0).Max();
            var tier = ServiceTier.RatesOf(usage.ServiceTier);

            return AllRates.FirstOrDefault(rates => rates.Tier == tier && rates.AbovePromptTokens == above)?.Rates;
        }

        /// <summary>
        /// Compares the standard input, cached input and output prices.
        /// </summary>
        public bool CostsTheSameAs(ModelPrice other)
        {
            return IsSame(InputPrice, other.InputPrice)
                && IsSame(CachedInputPrice, other.CachedInputPrice)
                && IsSame(OutputPrice, other.OutputPrice);
        }

        private static bool IsSame(double? first, double? second)
        {
            return first.HasValue == second.HasValue && Math.Abs((first ?? 0) - (second ?? 0)) < 0.00001;
        }
    }

    /// <summary>
    /// The price list together with the user's own prices. It decides which price a model has.
    /// </summary>
    public class PriceBook
    {
        private readonly Dictionary<(string, string), ModelPrice> _own;
        private readonly Dictionary<(string, string), ModelPrice> _listed;

        public PriceBook(IEnumerable<ModelPrice> own, IEnumerable<ModelPrice> listed)
        {
            _own = own.ToDictionary(price => (price.ProviderId, price.ApiModelId));
            _listed = listed.ToDictionary(price => (price.ProviderId, price.ApiModelId));
        }

        public IReadOnlyCollection<ModelPrice> Own => _own.Values;
        public IReadOnlyCollection<ModelPrice> Listed => _listed.Values;

        /// <summary>
        /// Finds the price of a provider's model. A dated name, such as gpt-5.5-2026-04-23 or claude-haiku-4-5-20251001, falls back to the name without the date.
        /// </summary>
        public ModelPrice? Find(string providerId, string apiModelId)
        {
            return FindExact(providerId, apiModelId) ?? FindExact(providerId, PriceList.WithoutDate(apiModelId));
        }

        /// <summary>
        /// The price the user entered under exactly this name.
        /// </summary>
        public ModelPrice? FindOwn(string providerId, string apiModelId)
        {
            return _own.GetValueOrDefault((providerId, apiModelId));
        }

        /// <summary>
        /// The same prices after an update of the list. A model that the new list leaves out keeps its price.
        /// </summary>
        public PriceBook With(IEnumerable<ModelPrice> listed)
        {
            var merged = new Dictionary<(string, string), ModelPrice>(_listed);
            foreach (var price in listed)
                merged[(price.ProviderId, price.ApiModelId)] = price;

            return new PriceBook(_own.Values, merged.Values);
        }

        private ModelPrice? FindExact(string providerId, string apiModelId)
        {
            return FindOwn(providerId, apiModelId) ?? _listed.GetValueOrDefault((providerId, apiModelId));
        }
    }
}
