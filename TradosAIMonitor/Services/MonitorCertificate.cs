using System;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// The application's own root certificate, which signs the certificates that Trados Studio sees while its calls are recorded.
    /// Each user has one. The file is encrypted for the user's Windows account, because it holds the private key.
    /// </summary>
    public static class MonitorCertificate
    {
        public const string Name = "Trados AI Monitor";

        private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";
        private const string NameConstraints = "2.5.29.30";
        private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TradosAIMonitor",
            "certificate.dat");

        public static X509Certificate2 LoadOrCreate()
        {
            return LoadOrCreate(FilePath, Provider.All.Select(provider => provider.Host).ToList(), DateTime.Now);
        }

        /// <summary>
        /// The saved certificate. A new one when there is none, when it can't be read, when it is about to expire,
        /// or when it was made for other hosts.
        /// </summary>
        public static X509Certificate2 LoadOrCreate(string path, IReadOnlyList<string> hosts, DateTime now)
        {
            var saved = Load(path);
            if (saved != null && saved.NotAfter - now > RenewBefore && IsFor(saved, hosts))
                return saved;

            LogManager.Info(saved == null ? "Creating the certificate" : "Renewing the certificate");
            using var created = Create(hosts, now);
            var contents = created.Export(X509ContentType.Pfx);

            // Written under another name first, so that a failure never leaves half a file
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var newPath = path + ".new";
            File.WriteAllBytes(newPath, ProtectedData.Protect(contents, null, DataProtectionScope.CurrentUser));
            File.Move(newPath, path, overwrite: true);

            return Open(contents);
        }

        private static X509Certificate2? Load(string path)
        {
            if (!File.Exists(path))
                return null;

            try
            {
                return Open(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException)
            {
                LogManager.Warn("The saved certificate could not be read, so a new one is needed");
                return null;
            }
        }

        // The key stays in memory: Windows would otherwise write it to the user's key folder.
        // It has to be exportable, because the proxy library signs with its own code
        private static X509Certificate2 Open(byte[] contents)
        {
            return X509CertificateLoader.LoadPkcs12(contents, "", X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
        }

        private static X509Certificate2 Create(IReadOnlyList<string> hosts, DateTime now)
        {
            using var key = RSA.Create(3072);
            var request = new CertificateRequest(CreateName(), key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(ServerAuthentication) }, false));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            request.CertificateExtensions.Add(new X509Extension(NameConstraints, LimitTo(hosts), true));
            return request.CreateSelfSigned(new DateTimeOffset(now).AddDays(-1), new DateTimeOffset(now).AddYears(2));
        }

        // The proxy library writes names as UTF-8, and Windows compares them byte by byte.
        // .NET's own way of writing this name differs, and Windows then trusts nothing that this certificate signs
        private static X500DistinguishedName CreateName()
        {
            var writer = new AsnWriter(AsnEncodingRules.DER);
            using (writer.PushSequence())
            using (writer.PushSetOf())
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier("2.5.4.3");
                writer.WriteCharacterString(UniversalTagNumber.UTF8String, Name);
            }

            return new X500DistinguishedName(writer.Encode());
        }

        // Windows accepts what this certificate signs for these hosts only, so a stolen key can't imitate any other site
        private static byte[] LimitTo(IReadOnlyList<string> hosts)
        {
            var writer = new AsnWriter(AsnEncodingRules.DER);
            using (writer.PushSequence())
            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
            {
                foreach (var host in hosts)
                {
                    using (writer.PushSequence())
                        writer.WriteCharacterString(UniversalTagNumber.IA5String, host, new Asn1Tag(TagClass.ContextSpecific, 2));
                }
            }

            return writer.Encode();
        }

        private static bool IsFor(X509Certificate2 certificate, IReadOnlyList<string> hosts)
        {
            return certificate.Extensions[NameConstraints]?.RawData.AsSpan().SequenceEqual(LimitTo(hosts)) == true;
        }

        /// <summary>
        /// Whether a certificate is one that this application made before the current one.
        /// </summary>
        public static bool IsReplacedBy(X509Certificate2 certificate, X509Certificate2 current)
        {
            return IsOurs(certificate) && certificate.Thumbprint != current.Thumbprint;
        }

        /// <summary>
        /// Whether this application made a certificate, now or earlier.
        /// </summary>
        public static bool IsOurs(X509Certificate2 certificate)
        {
            return certificate.SubjectName.RawData.AsSpan().SequenceEqual(CreateName().RawData)
                && certificate.Extensions[NameConstraints] != null;
        }

        /// <summary>
        /// Deletes the file with the private key.
        /// </summary>
        public static void Delete()
        {
            try
            {
                File.Delete(FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogManager.Error(ex, "Error deleting the certificate's file");
            }
        }
    }
}
