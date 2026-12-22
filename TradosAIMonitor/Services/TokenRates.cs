using System;
using System.Collections.Generic;
using System.Linq;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// What tokens cost, in US dollars per million.
    /// </summary>
    /// <param name="CachedInputPrice">Null when cached tokens cost the same as input.</param>
    /// <param name="CacheWritePrice">Null when tokens written to the cache cost the same as input.</param>
    public record TokenRates(double InputPrice, double? CachedInputPrice, double? CacheWritePrice, double OutputPrice)
    {
        public double CostOf(TokenUsage usage)
        {
            // Both are part of the prompt tokens, and each token is charged once
            var plain = Math.Max(0, usage.PromptTokens - usage.CachedTokens - usage.CacheWriteTokens);

            return (plain * InputPrice
                + usage.CachedTokens * (CachedInputPrice ?? InputPrice)
                + usage.CacheWriteTokens * (CacheWritePrice ?? InputPrice)
                + usage.CompletionTokens * OutputPrice) / 1_000_000.0;
        }
    }

    /// <summary>
    /// The rates of a service tier for prompts with more than a number of tokens.
    /// </summary>
    /// <param name="AbovePromptTokens">0 for the rates of short prompts. Longer ones have the higher rates for all their tokens.</param>
    public record TierRates(string Tier, int AbovePromptTokens, TokenRates Rates)
    {
        /// <summary>
        /// Standard first, then the other tiers, with the rates of short prompts before those of long ones.
        /// </summary>
        public static List<TierRates> InOrder(IEnumerable<TierRates> rates)
        {
            return rates
                .OrderByDescending(rate => rate.Tier == ServiceTier.Standard)
                .ThenByDescending(rate => rate.Tier, StringComparer.Ordinal)
                .ThenBy(rate => rate.AbovePromptTokens)
                .ToList();
        }
    }

    /// <summary>
    /// The service tiers with rates of their own, by the names that OpenAI gives them in a response. Anthropic's name for the default one is standard.
    /// </summary>
    public static class ServiceTier
    {
        public const string Standard = "default";
        public const string Priority = "priority";
        public const string Flex = "flex";

        /// <summary>
        /// The tier whose rates apply. A call that does not name its tier was charged at the standard rates.
        /// </summary>
        public static string RatesOf(string? tier)
        {
            return tier switch
            {
                null or "" or "auto" or "standard" => Standard,
                // Another name for the same tier
                "fast" => Priority,
                _ => tier
            };
        }
    }
}
