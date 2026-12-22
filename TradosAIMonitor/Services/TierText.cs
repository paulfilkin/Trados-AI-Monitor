using TradosAIMonitor.Resources;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// The names of the service tiers and their rates, as the user sees them.
    /// </summary>
    public static class TierText
    {
        public static string Name(string tier)
        {
            return ServiceTier.RatesOf(tier) switch
            {
                ServiceTier.Standard => Strings.Tier_Standard,
                ServiceTier.Priority => Strings.Tier_Priority,
                ServiceTier.Flex => Strings.Tier_Flex,
                _ => tier
            };
        }

        public static string Name(string tier, int abovePromptTokens)
        {
            return abovePromptTokens == 0 ? Name(tier) : string.Format(Strings.Tier_LongPrompt, Name(tier), abovePromptTokens);
        }
    }
}
