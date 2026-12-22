using System.Collections.Generic;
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
        /// The date the prices were checked. A later date than the user's makes Settings offer the update.
        /// </summary>
        public const string Version = "2026-12-22";

        /// <summary>
        /// The version that the prices were first given one. Used for a database that has none.
        /// </summary>
        public const string FirstVersion = "2025-11-30";

        public static readonly IReadOnlyList<DefaultModelPricing> Models = new List<DefaultModelPricing>
        {
            // GPT-4o series
            new("gpt-4o", "GPT-4o", 2.50, 1.25, 10.00, FirstVersion),
            new("gpt-4o-2024-05-13", "GPT-4o (2024-05-13)", 5.00, null, 15.00, "2026-12-22"), // Costs more than gpt-4o
            new("gpt-4o-mini", "GPT-4o mini", 0.15, 0.075, 0.60, FirstVersion),

            // GPT-4.1 series
            new("gpt-4.1", "GPT-4.1", 2.00, 0.50, 8.00, FirstVersion),
            new("gpt-4.1-mini", "GPT-4.1 mini", 0.40, 0.10, 1.60, FirstVersion),
            new("gpt-4.1-nano", "GPT-4.1 nano", 0.10, 0.025, 0.40, FirstVersion),

            // GPT-5 series
            new("gpt-5", "GPT-5", 1.25, 0.125, 10.00, FirstVersion),
            new("gpt-5-mini", "GPT-5 mini", 0.25, 0.025, 2.00, FirstVersion),
            new("gpt-5-nano", "GPT-5 nano", 0.05, 0.005, 0.40, FirstVersion),
            new("gpt-5.1", "GPT-5.1", 1.25, 0.125, 10.00, "2026-12-22"),
            new("gpt-5.2", "GPT-5.2", 1.75, 0.175, 14.00, "2026-12-22"),
            new("gpt-5.4", "GPT-5.4", 2.50, 0.25, 15.00, "2026-12-22"),
            new("gpt-5.4-mini", "GPT-5.4 mini", 0.75, 0.075, 4.50, "2026-12-22"),
            new("gpt-5.4-nano", "GPT-5.4 nano", 0.20, 0.02, 1.25, "2026-12-22"),
            new("gpt-5.5", "GPT-5.5", 5.00, 0.50, 30.00, "2026-12-22"),
            new("gpt-5.6-sol", "GPT-5.6 Sol", 5.00, 0.50, 30.00, "2026-12-22"),
            new("gpt-5.6-terra", "GPT-5.6 Terra", 2.00, 0.20, 12.00, "2026-12-22"),
            new("gpt-5.6-luna", "GPT-5.6 Luna", 0.20, 0.02, 1.20, "2026-12-22"),

            // GPT-6 series
            new("gpt-6-astra", "GPT-6 Astra", 10.00, 1.00, 50.00, "2026-12-22"),
            new("gpt-6-sol", "GPT-6 Sol", 2.00, 0.20, 10.00, "2026-12-22"),
            new("gpt-6-luna", "GPT-6 Luna", 0.10, 0.01, 0.50, "2026-12-22"),
            new("gpt-6.1-sol", "GPT-6.1 Sol", 2.00, 0.10, 10.00, "2026-12-22"),
            new("gpt-6.1-terra", "GPT-6.1 Terra", 1.00, 0.05, 5.00, "2026-12-22"),
            new("gpt-6.2-astra", "GPT-6.2 Astra", 8.00, 0.40, 40.00, "2026-12-22"),
            new("gpt-6.2-sol", "GPT-6.2 Sol", 2.00, 0.10, 10.00, "2026-12-22"),
            new("gpt-6.3-astra", "GPT-6.3 Astra", 8.00, 0.40, 40.00, "2026-12-22"),

            // o1 series (reasoning)
            new("o1-mini", "o1-mini", 1.10, 0.55, 4.40, FirstVersion),

            // o3 series (reasoning)
            new("o3", "o3", 2.00, 0.50, 8.00, FirstVersion),
            new("o3-mini", "o3-mini", 1.10, 0.55, 4.40, FirstVersion),

            // o4 series (reasoning)
            new("o4-mini", "o4-mini", 1.10, 0.275, 4.40, FirstVersion),
        };

        /// <summary>
        /// Finds the installed price of a provider's model. Null when there is none.
        /// </summary>
        public static DefaultModelPricing? Find(string providerId, string apiModelId)
        {
            return providerId == Provider.OpenAI.Id ? Models.FirstOrDefault(model => model.ApiModelId == apiModelId) : null;
        }
    }

    /// <param name="AddedIn">The version the model first appeared in, which tells a new model from one the user has deleted.</param>
    public record DefaultModelPricing(
        string ApiModelId,
        string ModelName,
        double InputPrice,
        double? CachedInputPrice,
        double OutputPrice,
        string AddedIn);
}
