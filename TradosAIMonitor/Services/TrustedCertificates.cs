using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// The certificates that Windows trusts for this user. Windows itself asks the user before one is added or deleted.
    /// </summary>
    public static class TrustedCertificates
    {
        // Versions up to 1.3.2 let the proxy library make a certificate in the program's own folder.
        // Other programs use the same library and the same name, so only the one in that file is known to be ours
        private const string EarlierFileName = "rootCert.pfx";
        private const string EarlierName = "CN=Titanium Root Certificate Authority";

        private static string EarlierFilePath => Path.Combine(AppContext.BaseDirectory, EarlierFileName);

        public static bool Contains(X509Certificate2 certificate)
        {
            return Find(StoreName.Root, found => found.Thumbprint == certificate.Thumbprint).Count > 0;
        }

        /// <summary>
        /// Asks Windows to trust the certificate. Only the public part is added. The user can refuse.
        /// </summary>
        public static void Add(X509Certificate2 certificate)
        {
            try
            {
                using var publicPart = X509CertificateLoader.LoadCertificate(certificate.RawData);
                using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadWrite);
                store.Add(publicPart);
                LogManager.Info("Windows trusts the certificate");
            }
            catch (CryptographicException ex)
            {
                LogManager.Warn($"The certificate was not added to the trusted ones: {ex.Message}");
            }
        }

        /// <summary>
        /// Whether Windows trusts a certificate that the application no longer needs, and will ask before it is deleted.
        /// </summary>
        public static bool HasEarlier(X509Certificate2 current)
        {
            return Find(StoreName.Root, IsEarlier(current)).Count > 0;
        }

        /// <summary>
        /// Removes the certificates that the application made before the current one, with their keys.
        /// </summary>
        public static void RemoveEarlier(X509Certificate2 current)
        {
            Remove(IsEarlier(current), alsoTrusted: true);
        }

        /// <summary>
        /// Whether Windows trusts any certificate of this application.
        /// </summary>
        public static bool HasAny()
        {
            return Find(StoreName.Root, IsAnyOfOurs()).Count > 0;
        }

        /// <summary>
        /// Removes every certificate of this application, with their keys.
        /// </summary>
        public static void RemoveAll()
        {
            Remove(IsAnyOfOurs(), alsoTrusted: true);
        }

        /// <summary>
        /// Removes the keys only, for when the user can't be asked. The certificates stay trusted, but nobody can use them.
        /// </summary>
        public static void RemoveKeys()
        {
            Remove(IsAnyOfOurs(), alsoTrusted: false);
        }

        private static void Remove(Predicate<X509Certificate2> isMatch, bool alsoTrusted)
        {
            try
            {
                // The key goes first, so that nobody can use the certificate even if the user refuses to delete it
                foreach (var certificate in Find(StoreName.My, isMatch))
                {
                    DeleteKey(certificate);
                    Remove(StoreName.My, certificate);
                }

                var trusted = alsoTrusted ? Find(StoreName.Root, isMatch) : new List<X509Certificate2>();
                File.Delete(EarlierFilePath);
                foreach (var certificate in trusted)
                    Remove(StoreName.Root, certificate);
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error removing a certificate");
            }
        }

        private static Predicate<X509Certificate2> IsEarlier(X509Certificate2 current)
        {
            var thumbprint = ReadEarlierThumbprint(EarlierFilePath);
            return certificate => certificate.Thumbprint == thumbprint || MonitorCertificate.IsReplacedBy(certificate, current);
        }

        private static Predicate<X509Certificate2> IsAnyOfOurs()
        {
            var thumbprint = ReadEarlierThumbprint(EarlierFilePath);
            return certificate => certificate.Thumbprint == thumbprint || MonitorCertificate.IsOurs(certificate);
        }

        /// <summary>
        /// Identifies the certificate in an earlier version's file. Null when there is none, or when it is not the proxy library's.
        /// </summary>
        public static string? ReadEarlierThumbprint(string path)
        {
            if (!File.Exists(path))
                return null;

            try
            {
                using var certificate = X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(path), "", X509KeyStorageFlags.EphemeralKeySet);
                return certificate.Subject == EarlierName ? certificate.Thumbprint : null;
            }
            catch (CryptographicException ex)
            {
                LogManager.Warn($"The earlier certificate could not be read: {ex.Message}");
                return null;
            }
        }

        private static List<X509Certificate2> Find(StoreName storeName, Predicate<X509Certificate2> isMatch)
        {
            using var store = new X509Store(storeName, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly);
            return store.Certificates.Where(certificate => isMatch(certificate)).ToList();
        }

        private static void Remove(StoreName storeName, X509Certificate2 certificate)
        {
            try
            {
                using var store = new X509Store(storeName, StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadWrite);
                store.Remove(certificate);
                LogManager.Info($"A certificate was removed from {storeName}");
            }
            catch (CryptographicException ex)
            {
                LogManager.Warn($"A certificate was not removed from {storeName}: {ex.Message}");
            }
        }

        /// <summary>
        /// Deletes the private key that Windows keeps for a certificate. Removing the certificate leaves it behind.
        /// </summary>
        public static void DeleteKey(X509Certificate2 certificate)
        {
            try
            {
                using var key = certificate.GetRSAPrivateKey();
                if (key is RSACng cng)
                {
                    cng.Key.Delete();
                }
                else if (key is RSACryptoServiceProvider provider)
                {
                    provider.PersistKeyInCsp = false;
                    provider.Clear();
                }
            }
            catch (CryptographicException)
            {
                // The certificate can name a key that Windows no longer has
                LogManager.Info("A certificate had no key to delete");
            }
        }
    }
}
