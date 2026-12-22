using System;
using System.Security.Cryptography;
using System.Text;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Encrypts the API keys with Windows' data protection, so that only the user's own Windows account can read them.
    /// </summary>
    public static class KeyProtection
    {
        /// <summary>
        /// The key as it is stored. Empty when there is no key, or when Windows can't encrypt it: it is never stored as plain text.
        /// </summary>
        public static string Protect(string key)
        {
            if (key.Length == 0)
                return "";

            try
            {
                return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException ex)
            {
                LogManager.Error(ex, "An API key could not be encrypted, so it is not saved");
                return "";
            }
        }

        /// <summary>
        /// The key that was stored. Empty when it can't be decrypted, as in a database from another computer or account.
        /// </summary>
        public static string Unprotect(string stored)
        {
            if (stored.Length == 0)
                return "";

            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser));
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                LogManager.Warn("A saved API key could not be decrypted, so it has to be entered again");
                return "";
            }
        }
    }
}
