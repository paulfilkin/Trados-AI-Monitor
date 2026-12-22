using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TradosAIMonitor.Services;

namespace TradosAIMonitor.Data
{
    /// <summary>
    /// The prices the application is installed with, in US dollars per million tokens. All of them are OpenAI's.
    /// Standard rates for short inputs, from https://developers.openai.com/api/docs/pricing.
    /// </summary>
    public static class DefaultPricing
    {
        /// <summary>
        /// The date the prices were checked. A later date than the user's puts them in the price list.
        /// </summary>
        public const string Version = "2026-12-22";

        public static readonly IReadOnlyList<ModelPrice> Prices = new List<ModelPrice>
        {
            // GPT-4o series
            OpenAI("gpt-4o", 2.50, 1.25, 10.00),
            OpenAI("gpt-4o-2024-05-13", 5.00, null, 15.00), // Costs more than gpt-4o
            OpenAI("gpt-4o-mini", 0.15, 0.075, 0.60),

            // GPT-4.1 series
            OpenAI("gpt-4.1", 2.00, 0.50, 8.00),
            OpenAI("gpt-4.1-mini", 0.40, 0.10, 1.60),
            OpenAI("gpt-4.1-nano", 0.10, 0.025, 0.40),

            // GPT-5 series
            OpenAI("gpt-5", 1.25, 0.125, 10.00),
            OpenAI("gpt-5-mini", 0.25, 0.025, 2.00),
            OpenAI("gpt-5-nano", 0.05, 0.005, 0.40),
            OpenAI("gpt-5.1", 1.25, 0.125, 10.00),
            OpenAI("gpt-5.2", 1.75, 0.175, 14.00),
            OpenAI("gpt-5.4", 2.50, 0.25, 15.00),
            OpenAI("gpt-5.4-mini", 0.75, 0.075, 4.50),
            OpenAI("gpt-5.4-nano", 0.20, 0.02, 1.25),
            OpenAI("gpt-5.5", 5.00, 0.50, 30.00),
            OpenAI("gpt-5.6-sol", 5.00, 0.50, 30.00),
            OpenAI("gpt-5.6-terra", 2.00, 0.20, 12.00),
            OpenAI("gpt-5.6-luna", 0.20, 0.02, 1.20),

            // GPT-6 series
            OpenAI("gpt-6-astra", 10.00, 1.00, 50.00),
            OpenAI("gpt-6-sol", 2.00, 0.20, 10.00),
            OpenAI("gpt-6-luna", 0.10, 0.01, 0.50),
            OpenAI("gpt-6.1-sol", 2.00, 0.10, 10.00),
            OpenAI("gpt-6.1-terra", 1.00, 0.05, 5.00),
            OpenAI("gpt-6.2-astra", 8.00, 0.40, 40.00),
            OpenAI("gpt-6.2-sol", 2.00, 0.10, 10.00),
            OpenAI("gpt-6.3-astra", 8.00, 0.40, 40.00),

            // o1 series (reasoning)
            OpenAI("o1-mini", 1.10, 0.55, 4.40),

            // o3 series (reasoning)
            OpenAI("o3", 2.00, 0.50, 8.00),
            OpenAI("o3-mini", 1.10, 0.55, 4.40),

            // o4 series (reasoning)
            OpenAI("o4-mini", 1.10, 0.275, 4.40),
        };

        /// <summary>
        /// Finds the installed price of a provider's model. Null when there is none.
        /// </summary>
        public static ModelPrice? Find(string providerId, string apiModelId)
        {
            return Prices.FirstOrDefault(price => price.ProviderId == providerId && price.ApiModelId == apiModelId);
        }

        private static ModelPrice OpenAI(string apiModelId, double input, double? cached, double output)
        {
            return new ModelPrice(Provider.OpenAI.Id, apiModelId, input, cached, output, null, DateTime.Parse(Version, CultureInfo.InvariantCulture), false);
        }
    }
}
