using System;
using System.Collections.Generic;
using System.Linq;
using TradosAIMonitor.Services;
using static TradosAIMonitor.Services.ServiceTier;

namespace TradosAIMonitor.Data
{
    /// <summary>
    /// The prices the application is installed with, in US dollars per million tokens.
    /// OpenAI's are from https://developers.openai.com/api/docs/pricing. The models that page no longer lists have the prices of the LiteLLM list.
    /// Anthropic's are from https://platform.claude.com/docs/en/about-claude/pricing, with the prices of the 5-minute cache.
    /// Google's are from https://aistudio.google.com/docs/pricing, with the prices of text. Gemini 3.5 Flash is not on that page and has the prices of the LiteLLM list.
    /// </summary>
    public static class DefaultPricing
    {
        /// <summary>
        /// The date the prices were checked, with a letter when they changed again that day. A later version than the user's puts them in the price list.
        /// </summary>
        public const string Version = "2026-12-22d";

        /// <summary>
        /// The date the prices were checked.
        /// </summary>
        public static readonly DateTime Checked = new DateTime(2026, 12, 22);

        // A prompt with more tokens than this has the higher rates of long prompts
        private const int LongPrompt = 272_000;
        private const int LongHaikuPrompt = 100_000;
        private const int LongGeminiPrompt = 200_000;

        // Each line has the input, cached input, cache write and output prices
        public static readonly IReadOnlyList<ModelPrice> Prices = new List<ModelPrice>
        {
            // GPT-4o series
            OpenAI("gpt-4o", 2.50, 1.25, null, 10.00,
                Short(Priority, 4.25, 2.125, null, 17.00)),
            OpenAI("gpt-4o-2024-05-13", 5.00, null, null, 15.00,
                Short(Priority, 8.75, null, null, 26.25)), // Costs more than gpt-4o
            OpenAI("gpt-4o-mini", 0.15, 0.075, null, 0.60,
                Short(Priority, 0.25, 0.125, null, 1.00)),

            // GPT-4.1 series
            OpenAI("gpt-4.1", 2.00, 0.50, null, 8.00,
                Short(Priority, 3.50, 0.875, null, 14.00)),
            OpenAI("gpt-4.1-mini", 0.40, 0.10, null, 1.60,
                Short(Priority, 0.70, 0.175, null, 2.80)),
            OpenAI("gpt-4.1-nano", 0.10, 0.025, null, 0.40,
                Short(Priority, 0.20, 0.05, null, 0.80)),

            // GPT-5 series
            OpenAI("gpt-5", 1.25, 0.125, null, 10.00,
                Short(Priority, 2.50, 0.25, null, 20.00),
                Short(Flex, 0.625, 0.0625, null, 5.00)),
            OpenAI("gpt-5-mini", 0.25, 0.025, null, 2.00,
                Short(Priority, 0.45, 0.045, null, 3.60),
                Short(Flex, 0.125, 0.0125, null, 1.00)),
            OpenAI("gpt-5-nano", 0.05, 0.005, null, 0.40,
                Short(Flex, 0.025, 0.0025, null, 0.20)),
            OpenAI("gpt-5.1", 1.25, 0.125, null, 10.00,
                Short(Priority, 2.50, 0.25, null, 20.00),
                Short(Flex, 0.625, 0.0625, null, 5.00)),
            OpenAI("gpt-5.2", 1.75, 0.175, null, 14.00,
                Short(Priority, 3.50, 0.35, null, 28.00),
                Short(Flex, 0.875, 0.0875, null, 7.00)),
            OpenAI("gpt-5.4", 2.50, 0.25, null, 15.00,
                Long(Standard, 5.00, 0.50, null, 22.50),
                Short(Priority, 5.00, 0.50, null, 30.00),
                Short(Flex, 1.25, 0.13, null, 7.50),
                Long(Flex, 2.50, 0.25, null, 11.25)),
            OpenAI("gpt-5.4-mini", 0.75, 0.075, null, 4.50,
                Short(Priority, 1.50, 0.15, null, 9.00),
                Short(Flex, 0.375, 0.0375, null, 2.25)),
            OpenAI("gpt-5.4-nano", 0.20, 0.02, null, 1.25,
                Short(Flex, 0.10, 0.01, null, 0.625)),
            OpenAI("gpt-5.5", 5.00, 0.50, null, 30.00,
                Long(Standard, 10.00, 1.00, null, 45.00),
                Short(Priority, 12.50, 1.25, null, 75.00),
                Short(Flex, 2.50, 0.25, null, 15.00),
                Long(Flex, 5.00, 0.50, null, 22.50)),
            OpenAI("gpt-5.6-sol", 5.00, 0.50, 6.25, 30.00,
                Long(Standard, 10.00, 1.00, 12.50, 45.00),
                Short(Priority, 10.00, 1.00, 12.50, 60.00),
                Long(Priority, 20.00, 2.00, 25.00, 90.00),
                Short(Flex, 2.50, 0.25, 3.125, 15.00),
                Long(Flex, 5.00, 0.50, 6.25, 22.50)),
            OpenAI("gpt-5.6-terra", 2.00, 0.20, 2.50, 12.00,
                Long(Standard, 4.00, 0.40, 5.00, 18.00),
                Short(Priority, 4.00, 0.40, 5.00, 24.00),
                Long(Priority, 8.00, 0.80, 10.00, 36.00),
                Short(Flex, 1.00, 0.10, 1.25, 6.00),
                Long(Flex, 2.00, 0.20, 2.50, 9.00)),
            OpenAI("gpt-5.6-luna", 0.20, 0.02, 0.25, 1.20,
                Long(Standard, 0.40, 0.04, 0.50, 1.80),
                Short(Priority, 0.40, 0.04, 0.50, 2.40),
                Long(Priority, 0.80, 0.08, 1.00, 3.60),
                Short(Flex, 0.10, 0.01, 0.125, 0.60),
                Long(Flex, 0.20, 0.02, 0.25, 0.90)),

            // GPT-6 series
            OpenAI("gpt-6-astra", 10.00, 1.00, 12.50, 50.00,
                Long(Standard, 20.00, 2.00, 25.00, 75.00),
                Short(Priority, 20.00, 2.00, 25.00, 100.00),
                Long(Priority, 40.00, 4.00, 50.00, 150.00),
                Short(Flex, 5.00, 0.50, 6.25, 25.00),
                Long(Flex, 10.00, 1.00, 12.50, 37.50)),
            OpenAI("gpt-6-sol", 2.00, 0.20, 2.50, 10.00,
                Long(Standard, 4.00, 0.40, 5.00, 15.00),
                Short(Priority, 4.00, 0.40, 5.00, 20.00),
                Long(Priority, 8.00, 0.80, 10.00, 30.00),
                Short(Flex, 1.00, 0.10, 1.25, 5.00),
                Long(Flex, 2.00, 0.20, 2.50, 7.50)),
            OpenAI("gpt-6-luna", 0.10, 0.01, 0.125, 0.50,
                Long(Standard, 0.20, 0.02, 0.25, 0.75),
                Short(Priority, 0.20, 0.02, 0.25, 1.00),
                Long(Priority, 0.40, 0.04, 0.50, 1.50),
                Short(Flex, 0.05, 0.005, 0.0625, 0.25),
                Long(Flex, 0.10, 0.01, 0.125, 0.375)),
            OpenAI("gpt-6.1-sol", 2.00, 0.10, 2.50, 10.00,
                Long(Standard, 4.00, 0.20, 5.00, 15.00),
                Short(Priority, 4.00, 0.20, 5.00, 20.00),
                Long(Priority, 8.00, 0.40, 10.00, 30.00),
                Short(Flex, 1.00, 0.05, 1.25, 5.00),
                Long(Flex, 2.00, 0.10, 2.50, 7.50)),
            OpenAI("gpt-6.1-terra", 1.00, 0.05, 1.25, 5.00,
                Long(Standard, 2.00, 0.10, 2.50, 7.50),
                Short(Priority, 2.00, 0.10, 2.50, 10.00),
                Long(Priority, 4.00, 0.20, 5.00, 15.00),
                Short(Flex, 0.50, 0.025, 0.625, 2.50),
                Long(Flex, 1.00, 0.05, 1.25, 3.75)),
            OpenAI("gpt-6.2-astra", 8.00, 0.40, 10.00, 40.00,
                Long(Standard, 16.00, 0.80, 20.00, 60.00),
                Short(Priority, 16.00, 0.80, 20.00, 80.00),
                Long(Priority, 32.00, 1.60, 40.00, 120.00)),
            OpenAI("gpt-6.2-sol", 2.00, 0.10, 2.50, 10.00,
                Long(Standard, 4.00, 0.20, 5.00, 15.00),
                Short(Priority, 4.00, 0.20, 5.00, 20.00),
                Long(Priority, 8.00, 0.40, 10.00, 30.00)),
            OpenAI("gpt-6.3-astra", 8.00, 0.40, 10.00, 40.00,
                Long(Standard, 16.00, 0.80, 20.00, 60.00),
                Short(Priority, 16.00, 0.80, 20.00, 80.00),
                Long(Priority, 32.00, 1.60, 40.00, 120.00)),

            // o1 series (reasoning)
            OpenAI("o1-mini", 1.10, 0.55, null, 4.40),

            // o3 series (reasoning)
            OpenAI("o3", 2.00, 0.50, null, 8.00,
                Short(Priority, 3.50, 0.875, null, 14.00),
                Short(Flex, 1.00, 0.25, null, 4.00)),
            OpenAI("o3-mini", 1.10, 0.55, null, 4.40),

            // o4 series (reasoning)
            OpenAI("o4-mini", 1.10, 0.275, null, 4.40,
                Short(Priority, 2.00, 0.50, null, 8.00),
                Short(Flex, 0.55, 0.138, null, 2.20)),

            // Claude Fable and Mythos
            Anthropic("claude-fable-5", 10.00, 1.00, 12.50, 50.00),
            Anthropic("claude-fable-5-1", 10.00, 0.25, 12.50, 50.00),
            Anthropic("claude-fable-5-2", 8.00, 0.20, 10.00, 40.00),
            Anthropic("claude-mythos-5", 10.00, 1.00, 12.50, 50.00),
            Anthropic("claude-mythos-5-1", 10.00, 0.25, 12.50, 50.00),
            Anthropic("claude-mythos-5-2", 8.00, 0.20, 10.00, 40.00),

            // Claude Opus
            Anthropic("claude-opus-4-5", 5.00, 0.50, 6.25, 25.00),
            Anthropic("claude-opus-4-6", 5.00, 0.50, 6.25, 25.00),
            Anthropic("claude-opus-4-7", 5.00, 0.50, 6.25, 25.00),
            Anthropic("claude-opus-4-8", 5.00, 0.50, 6.25, 25.00),
            Anthropic("claude-opus-5", 5.00, 0.50, 6.25, 25.00),
            Anthropic("claude-opus-5-5", 4.00, 0.20, 5.00, 20.00),
            Anthropic("claude-opus-5-6", 4.00, 0.20, 5.00, 20.00),

            // Claude Sonnet
            Anthropic("claude-sonnet-4-5", 3.00, 0.30, 3.75, 15.00),
            Anthropic("claude-sonnet-4-6", 3.00, 0.30, 3.75, 15.00),
            Anthropic("claude-sonnet-5", 2.00, 0.20, 2.50, 10.00),
            Anthropic("claude-sonnet-5-5", 2.00, 0.10, 2.50, 10.00),
            Anthropic("claude-sonnet-5-6", 2.00, 0.10, 2.50, 10.00),

            // Claude Haiku
            Anthropic("claude-haiku-4-5", 1.00, 0.10, 1.25, 5.00),
            Anthropic("claude-haiku-5-5", 0.10, 0.01, 0.125, 0.50,
                new TierRates(Standard, LongHaikuPrompt, new TokenRates(0.50, 0.05, 0.625, 2.50))),

            // Gemini 4
            Gemini("gemini-4-carbon", 4.00, 0.20, 20.00,
                Short(Priority, 7.20, 0.36, null, 36.00),
                Short(Flex, 2.00, 0.10, null, 10.00)),
            Gemini("gemini-4-neon", 3.00, 0.15, 15.00,
                Short(Priority, 5.40, 0.27, null, 27.00),
                Short(Flex, 1.50, 0.075, null, 7.50)),
            Gemini("gemini-4-hydrogen", 1.50, 0.075, 7.50,
                Short(Priority, 2.70, 0.135, null, 13.50),
                Short(Flex, 0.75, 0.0375, null, 3.75)),
            Gemini("gemini-helium", 1.50, 0.075, 7.50,
                Short(Priority, 2.70, 0.135, null, 13.50),
                Short(Flex, 0.75, 0.0375, null, 3.75)),

            // Gemini 3. The prices of 3.8 Flash and 3.6 Flash double on 1 January 2027
            Gemini("gemini-3.8-flash", 0.75, 0.075, 3.75,
                Short(Priority, 1.35, 0.135, null, 6.75),
                Short(Flex, 0.375, 0.0375, null, 1.875)),
            Gemini("gemini-3.6-flash", 0.75, 0.075, 3.75,
                Short(Priority, 1.35, 0.135, null, 6.75),
                Short(Flex, 0.375, 0.0375, null, 1.875)),
            Gemini("gemini-3.5-flash", 1.50, 0.15, 9.00,
                Short(Priority, 2.70, 0.27, null, 16.20),
                Short(Flex, 0.75, 0.08, null, 4.50)),
            Gemini("gemini-3.5-flash-lite", 0.30, 0.03, 2.50,
                Short(Priority, 0.54, 0.05, null, 4.50),
                Short(Flex, 0.15, 0.02, null, 1.25)),
            Gemini("gemini-3.1-flash-lite", 0.25, 0.025, 1.50,
                Short(Priority, 0.45, 0.045, null, 2.70),
                Short(Flex, 0.125, 0.0125, null, 0.75)),
            Gemini("gemini-3.1-pro-preview", 2.00, 0.20, 12.00,
                new TierRates(Standard, LongGeminiPrompt, new TokenRates(4.00, 0.40, null, 18.00)),
                Short(Priority, 3.60, 0.36, null, 21.60),
                new TierRates(Priority, LongGeminiPrompt, new TokenRates(7.20, 0.72, null, 32.40)),
                Short(Flex, 1.00, 0.20, null, 6.00),
                new TierRates(Flex, LongGeminiPrompt, new TokenRates(2.00, 0.40, null, 9.00))),
            Gemini("gemini-3.1-pro-preview-customtools", 2.00, 0.20, 12.00,
                new TierRates(Standard, LongGeminiPrompt, new TokenRates(4.00, 0.40, null, 18.00)),
                Short(Priority, 3.60, 0.36, null, 21.60),
                new TierRates(Priority, LongGeminiPrompt, new TokenRates(7.20, 0.72, null, 32.40)),
                Short(Flex, 1.00, 0.20, null, 6.00),
                new TierRates(Flex, LongGeminiPrompt, new TokenRates(2.00, 0.40, null, 9.00))),
            Gemini("gemini-3-flash-preview", 0.50, 0.05, 3.00,
                Short(Priority, 0.90, 0.09, null, 5.40),
                Short(Flex, 0.25, 0.05, null, 1.50)),

            // Gemini 2.5
            Gemini("gemini-2.5-flash-lite", 0.10, 0.01, 0.40,
                Short(Priority, 0.18, 0.018, null, 0.72),
                Short(Flex, 0.05, 0.01, null, 0.20)),
        };

        /// <summary>
        /// Finds the installed price of a provider's model. Null when there is none.
        /// </summary>
        public static ModelPrice? Find(string providerId, string apiModelId)
        {
            return Prices.FirstOrDefault(price => price.ProviderId == providerId && price.ApiModelId == apiModelId);
        }

        private static ModelPrice OpenAI(string apiModelId, double input, double? cached, double? cacheWrite, double output, params TierRates[] extraRates)
        {
            return Installed(Provider.OpenAI, apiModelId, input, cached, cacheWrite, output, extraRates);
        }

        private static ModelPrice Anthropic(string apiModelId, double input, double cached, double cacheWrite, double output, params TierRates[] extraRates)
        {
            return Installed(Provider.Anthropic, apiModelId, input, cached, cacheWrite, output, extraRates);
        }

        // Writing to the cache costs nothing extra
        private static ModelPrice Gemini(string apiModelId, double input, double cached, double output, params TierRates[] extraRates)
        {
            return Installed(Provider.Gemini, apiModelId, input, cached, null, output, extraRates);
        }

        private static ModelPrice Installed(Provider provider, string apiModelId, double input, double? cached, double? cacheWrite, double output, TierRates[] extraRates)
        {
            return new ModelPrice(provider.Id, apiModelId, input, cached, output, null, Checked, false)
            {
                CacheWritePrice = cacheWrite,
                ExtraRates = TierRates.InOrder(extraRates)
            };
        }

        private static TierRates Short(string tier, double input, double? cached, double? cacheWrite, double output)
        {
            return new TierRates(tier, 0, new TokenRates(input, cached, cacheWrite, output));
        }

        private static TierRates Long(string tier, double input, double? cached, double? cacheWrite, double output)
        {
            return new TierRates(tier, LongPrompt, new TokenRates(input, cached, cacheWrite, output));
        }
    }
}
