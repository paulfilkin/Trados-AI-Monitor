using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TradosAIMonitor.Updates
{
    /// <summary>
    /// The newest release, as the website describes it.
    /// </summary>
    public sealed record UpdateRelease(
        string Product, string ReleaseChannel, string Version, long Size, string Sha256, string Signature, string KeyId, string DownloadUrl, string? Notes)
    {
        public const string StableChannel = "stable";

        /// <summary>
        /// The version as numbers. Null when it is not three of them, as for a trial version.
        /// </summary>
        public Version? Number => Parse(Version);

        /// <summary>
        /// The text that the publisher signed. Its form is the publishing tool's, so it can't change here alone.
        /// </summary>
        public string SignedText => string.Join("\n",
            "multifarious-update-v1", Product, Version, ReleaseChannel, Sha256.ToLowerInvariant(), Size.ToString(CultureInfo.InvariantCulture));

        // The version becomes part of a file name, so nothing but numbers gets through
        internal static Version? Parse(string? text)
        {
            return text != null && Regex.IsMatch(text, @"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z") ? System.Version.Parse(text) : null;
        }
    }
}
