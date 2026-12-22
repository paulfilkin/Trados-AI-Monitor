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
        /// Finds the price of a provider's model. A dated name, such as gpt-5.5-2026-04-23, falls back to the name without the date.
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
