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
        /// Returns null when the model has no price, or none for the tier of the call, so the cost is not known.
        /// </summary>
        public double? CalculateCost(string providerId, string apiModelId, TokenUsage usage)
        {
            return CalculateCost(_dbManager.GetPrices(), providerId, apiModelId, usage);
        }

        private static double? CalculateCost(PriceBook prices, string providerId, string apiModelId, TokenUsage usage)
        {
            // A call that was refused used nothing, so it cost nothing whatever the price
            if (usage.PromptTokens == 0 && usage.CompletionTokens == 0)
                return 0.0;

            var rates = prices.Find(providerId, apiModelId)?.RatesFor(usage);

            if (rates == null)
            {
                LogManager.Info($"Warning: No pricing found for model '{apiModelId}', tier '{ServiceTier.RatesOf(usage.ServiceTier)}', {usage.PromptTokens} prompt tokens. The cost is not known");
                return null;
            }

            return rates.CostOf(usage);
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

                int priced = 0;
                foreach (var call in model)
                {
                    var cost = CalculateCost(prices, call.ProviderId, call.Model, call.Usage);
                    if (cost.HasValue)
                    {
                        _dbManager.SetMissingCost(call.Id, cost.Value);
                        priced++;
                    }
                }

                if (priced > 0)
                    LogManager.Info($"Calls to '{model.Key.Model}' that had no price now have a cost: {priced}");
            }
        }
    }
}
