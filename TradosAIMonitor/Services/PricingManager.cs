using NLog;
using System;
using TradosAIMonitor.Data;

namespace TradosAIMonitor.Services
{
    public class PricingManager
    {
        private readonly DatabaseManager _dbManager;

        public PricingManager()
        {
            _dbManager = new DatabaseManager();
        }

        public double CalculateCost(string apiModelId, int promptTokens, int completionTokens, int cachedTokens = 0)
        {
            var pricing = _dbManager.GetPricing(apiModelId);

            if (pricing == null)
            {
                LogManager.Info($"Warning: No pricing found for model '{apiModelId}'. Cost will be $0.00");
                return 0.0;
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
    }
}