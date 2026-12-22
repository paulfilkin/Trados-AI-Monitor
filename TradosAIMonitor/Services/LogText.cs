using System;
using System.Text.RegularExpressions;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Takes the user's own details out of text for the log, because users send their logs when they ask for support.
    /// </summary>
    public static class LogText
    {
        private static readonly string UserFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // Windows can shorten a long name, as in C:\Users\JOHNSM~1\AppData, so the folder's own name is not enough
        private static readonly Regex OtherUserFolder = new(@"(?<=[\\/]Users[\\/]+)[^\\/:*?""<>|\r\n]+(?=[\\/])", RegexOptions.IgnoreCase);

        public static string WithoutUserName(string text) => WithoutUserName(text, UserFolder);

        public static string WithoutUserName(string text, string userFolder)
        {
            if (userFolder.Length > 0)
                text = text.Replace(userFolder, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);

            return OtherUserFolder.Replace(text, "...");
        }

        /// <summary>
        /// Which proxy settings there are, without the addresses. They can name a company's own servers.
        /// </summary>
        public static string Of(ProxySnapshot.ProxyState state)
        {
            return $"Enable={state.ProxyEnable}, Server={IsSet(state.ProxyServer)}, Exceptions={IsSet(state.ProxyOverride)}, PAC={IsSet(state.AutoConfigURL)}";
        }

        public static string IsSet(string? setting) => string.IsNullOrWhiteSpace(setting) ? "not set" : "set";
    }
}
