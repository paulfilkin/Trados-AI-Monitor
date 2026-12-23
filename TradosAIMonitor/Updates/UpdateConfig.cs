using System.Collections.Generic;
using System.IO;

namespace TradosAIMonitor.Updates
{
    /// <summary>
    /// Where updates come from, and the keys that prove they are the publisher's.
    /// </summary>
    public static class UpdateConfig
    {
        public const string Endpoint = "https://multifarious.filkin.com/wp-json/multifarious-updates/v1/products/trados-ai-monitor/latest";

        // Part of the signed text, so it has to be exactly the name that the website uses
        public const string Product = "trados-ai-monitor";

        /// <summary>
        /// The public keys by their id (ECDSA P-256). A release signed with any other key is refused.
        /// A new key goes in here, and out to the users, before the publisher signs with it.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> PublicKeys = new Dictionary<string, string>
        {
            ["tam-2026-1"] = """
                -----BEGIN PUBLIC KEY-----
                MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEFkey+x1Sse0Og8fdlAcVmQD7xB3K
                p5qTeEDEMkJb078SA8LlOh2EvrMZf2oaeOcJIYBLySP+8v93fP3DkEmu6g==
                -----END PUBLIC KEY-----
                """
        };

        /// <summary>
        /// Where installers are downloaded. It is emptied at the next start, because an installer can't delete itself.
        /// </summary>
        public static string DownloadFolder => Path.Combine(Path.GetTempPath(), "TradosAIMonitor", "Updates");
    }
}
