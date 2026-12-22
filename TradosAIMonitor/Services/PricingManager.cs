using System.Linq;
using TradosAIMonitor.Data;

namespace TradosAIMonitor.Services
{
    public class PricingManager
    {
        private readonly DatabaseManager _dbManager;

        public PricingManager(DatabaseManager dbManager)
        {
            _dbManager = dbManager;
        }

        /// <summary>
        /// Returns null when the model has no price, so the cost is not known.
        /// </summary>
        public double? CalculateCost(string providerId, string apiModelId, int promptTokens, int completionTokens, int cachedTokens = 0)
        {
            // A call that was refused used nothing, so it cost nothing whatever the price
            if (promptTokens == 0 && completionTokens == 0)
                return 0.0;

            var pricing = _dbManager.GetPrices().Find(providerId, apiModelId);

            if (pricing == null)
            {
                LogManager.Info($"Warning: No pricing found for model '{apiModelId}'. Its cost is not known");
                return null;
            }

            double cost = 0.0;

            // Calculate input cost (cached and uncached)
            if (cachedTokens > 0 && pricing.CachedInputPrice.HasValue)
            {
                int uncachedTokens = promptTokens - cachedTokens;
                cost += (uncachedTokens / 1_000_000.0) * pricing.InputPrice;
                cost += (cachedTokens / 1_000_000.0) * pricing.CachedInputPrice.Value;
            }
            else
            {
                cost += (promptTokens / 1_000_000.0) * pricing.InputPrice;
            }

            // Calculate output cost
            cost += (completionTokens / 1_000_000.0) * pricing.OutputPrice;

            return cost;
        }

        /// <summary>
        /// Gives the recorded calls that have no price a cost, where their model now has a price.
        /// </summary>
        public void PriceRecordedCalls()
        {
            var prices = _dbManager.GetPrices();
            foreach (var model in _dbManager.GetCallsWithoutPrice().GroupBy(call => (call.ProviderId, call.Model)))
            {
                if (prices.Find(model.Key.ProviderId, model.Key.Model) == null)
                    continue;

                foreach (var call in model)
                {
                    var cost = CalculateCost(call.ProviderId, call.Model, call.PromptTokens, call.CompletionTokens, call.CachedTokens);
                    if (cost.HasValue)
                        _dbManager.SetMissingCost(call.Id, cost.Value);
                }

                LogManager.Info($"Calls to '{model.Key.Model}' that had no price now have a cost: {model.Count()}");
            }
        }
    }
}
