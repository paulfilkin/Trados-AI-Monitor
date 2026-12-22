using System;
using System.Collections.Generic;
using System.Linq;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// An AI service whose calls the application records.
    /// </summary>
    /// <param name="Id">Stored in the database with each call and each price, so it must never change.</param>
    /// <param name="Name">The name the user knows it by.</param>
    /// <param name="Host">The only host that is decrypted for it.</param>
    /// <param name="CallPath">Part of the address of the calls that use tokens.</param>
    /// <param name="PricingPage">The provider's own page of prices.</param>
    public record Provider(string Id, string Name, string Host, string CallPath, string PricingPage)
    {
        public static readonly Provider OpenAI = new("openai", "OpenAI", "api.openai.com", "/chat/completions", "https://platform.openai.com/docs/pricing");

        public static readonly IReadOnlyList<Provider> All = new[] { OpenAI };

        /// <summary>
        /// Finds the provider a host belongs to. The whole name must match, because another host's name can contain it.
        /// </summary>
        public static Provider? ForHost(string hostname)
        {
            return All.FirstOrDefault(provider => string.Equals(hostname, provider.Host, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// The name to show for a provider's Id.
        /// </summary>
        public static string NameOf(string id)
        {
            return All.FirstOrDefault(provider => provider.Id == id)?.Name ?? id;
        }

        /// <summary>
        /// Whether an address on the provider's host is that of a call to record.
        /// </summary>
        public bool IsCall(string path)
        {
            return path.Contains(CallPath, StringComparison.Ordinal);
        }
    }
}
