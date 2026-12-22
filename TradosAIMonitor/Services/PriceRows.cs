using System;
using System.Collections.Generic;
using System.Linq;
using TradosAIMonitor.Data;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// A model on the Prices page. Price is null when the model has none.
    /// </summary>
    public record PriceRow(string ProviderId, string ApiModelId, int Calls, ModelPrice? Price)
    {
        public string ProviderName => Provider.NameOf(ProviderId);
    }

    /// <summary>
    /// Chooses the models that the Prices page lists.
    /// </summary>
    public static class PriceRows
    {
        /// <summary>
        /// The models the user has called or entered a price for. Those with no price come first, then the most called.
        /// </summary>
        public static List<PriceRow> Used(PriceBook prices, IEnumerable<CalledModel> called)
        {
            var calls = called.ToDictionary(model => (model.ProviderId, model.ApiModelId), model => model.Calls);

            return calls.Keys
                .Union(prices.Own.Select(price => (price.ProviderId, price.ApiModelId)))
                .Select(model => RowOf(prices, calls, model))
                .OrderBy(row => row.Price != null)
                .ThenByDescending(row => row.Calls)
                .ThenBy(row => row.ApiModelId, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// Every model whose name contains the text, called or not. Those that start with it come first.
        /// </summary>
        public static List<PriceRow> Search(PriceBook prices, IEnumerable<CalledModel> called, string text)
        {
            text = text.Trim();
            var calls = called.ToDictionary(model => (model.ProviderId, model.ApiModelId), model => model.Calls);

            return calls.Keys
                .Union(prices.Own.Concat(prices.Listed).Select(price => (price.ProviderId, price.ApiModelId)))
                .Where(model => model.ApiModelId.Contains(text, StringComparison.OrdinalIgnoreCase)
                                || Provider.NameOf(model.ProviderId).Contains(text, StringComparison.OrdinalIgnoreCase))
                .Select(model => RowOf(prices, calls, model))
                .OrderByDescending(row => row.ApiModelId.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                .ThenBy(row => row.ApiModelId, StringComparer.Ordinal)
                .ToList();
        }

        private static PriceRow RowOf(PriceBook prices, Dictionary<(string, string), int> calls, (string ProviderId, string ApiModelId) model)
        {
            return new PriceRow(model.ProviderId, model.ApiModelId, calls.GetValueOrDefault(model), prices.Find(model.ProviderId, model.ApiModelId));
        }
    }
}
