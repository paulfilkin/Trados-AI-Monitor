using System;
using System.Collections.Generic;
using System.Linq;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// The formats in which a provider reports what a call used.
    /// </summary>
    public enum CallFormat
    {
        /// <summary>OpenAI's chat completions, which Anthropic also offers.</summary>
        ChatCompletions,

        /// <summary>Chat completions as Google answers them. The model that answers can differ from the one in the request.</summary>
        GoogleChatCompletions,

        /// <summary>Anthropic's own Messages.</summary>
        Messages,

        /// <summary>OpenAI's Responses.</summary>
        Responses
    }

    /// <summary>
    /// The end of the address of calls that use tokens, and the format of those calls.
    /// </summary>
    public record CallAddress(string Path, CallFormat Format);

    /// <summary>
    /// An AI service whose calls the application records.
    /// </summary>
    /// <param name="Id">Stored in the database with each call and each price, so it must never change.</param>
    /// <param name="Name">The name the user knows it by.</param>
    /// <param name="Host">The only host that is decrypted for it.</param>
    /// <param name="Calls">The addresses of the calls to record.</param>
    /// <param name="PricingPage">The provider's own page of prices.</param>
    /// <param name="ExplainPath">The address on the host where Explain sends its calls, in the format of OpenAI's chat completions.</param>
    /// <param name="ExplainModel">The model that Explain uses until the user chooses another.</param>
    public record Provider(string Id, string Name, string Host, IReadOnlyList<CallAddress> Calls, string PricingPage, string ExplainPath, string ExplainModel)
    {
        public static readonly Provider OpenAI = new("openai", "OpenAI", "api.openai.com",
            new[] { new CallAddress("/chat/completions", CallFormat.ChatCompletions), new CallAddress("/v1/responses", CallFormat.Responses) },
            "https://platform.openai.com/docs/pricing", "/v1/chat/completions", "gpt-5.6-luna");

        public static readonly Provider Anthropic = new("anthropic", "Anthropic", "api.anthropic.com",
            new[] { new CallAddress("/v1/messages", CallFormat.Messages), new CallAddress("/chat/completions", CallFormat.ChatCompletions) },
            "https://platform.claude.com/docs/en/about-claude/pricing", "/v1/chat/completions", "claude-haiku-5-5");

        public static readonly Provider Gemini = new("gemini", "Google Gemini", "generativelanguage.googleapis.com",
            new[] { new CallAddress("/openai/chat/completions", CallFormat.GoogleChatCompletions) },
            "https://aistudio.google.com/docs/pricing", "/v1beta/openai/chat/completions", "gemini-3.5-flash-lite");

        public static readonly IReadOnlyList<Provider> All = new[] { OpenAI, Anthropic, Gemini };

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
        /// The provider with this Id. OpenAI, the first one the application had, when there is none.
        /// </summary>
        public static Provider WithId(string? id)
        {
            return All.FirstOrDefault(provider => provider.Id == id) ?? OpenAI;
        }

        /// <summary>
        /// The provider that a model with this name most likely belongs to, where nothing else says it.
        /// </summary>
        public static Provider ForModelName(string apiModelId)
        {
            return apiModelId.StartsWith("claude", StringComparison.OrdinalIgnoreCase) ? Anthropic
                : apiModelId.StartsWith("gemini", StringComparison.OrdinalIgnoreCase) ? Gemini
                : OpenAI;
        }

        /// <summary>
        /// The format of the calls to an address on the provider's host. Null when they are not recorded, such as those that only count tokens.
        /// </summary>
        public CallFormat? FormatOf(string path)
        {
            return Calls.FirstOrDefault(call => path.TrimEnd('/').EndsWith(call.Path, StringComparison.Ordinal))?.Format;
        }
    }
}
