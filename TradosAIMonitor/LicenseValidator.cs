using System;
using System.IO;
using System.Text;
using Sodium;

namespace TradosAIMonitor
{
    public static class LicenseValidator
    {
        // Your Ed25519 public key from WordPress (64 hex characters = 32 bytes)
        private const string PUBLIC_KEY_HEX = "80425fad4b6cc0bf79ada5e85170b3932d5a83bbc15a44e99e208869f9cc4349";

        // Gap pattern for email deinterleaving
        private static readonly int[] GapPattern = { 4, 3, 2, 2, 3, 4 };

        // License storage location
        private static readonly string LicenseDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TradosAIMonitor"
        );
        private static readonly string LicenseFilePath = Path.Combine(LicenseDirectory, "license.key");

        /// <summary>
        /// Validates a license key and returns the customer email if valid
        /// </summary>
        public static (bool IsValid, string Email, string ErrorMessage) ValidateLicense(string licenseKey)
        {
            try
            {
                // Remove any whitespace
                licenseKey = licenseKey.Trim();

                // Decode the Base64 license key
                string decoded;
                try
                {
                    byte[] decodedBytes = Convert.FromBase64String(licenseKey);
                    decoded = Encoding.UTF8.GetString(decodedBytes);
                }
                catch
                {
                    return (false, string.Empty, "Invalid license format. Please check and try again.");
                }

                // Split into interleaved email and signature
                var parts = decoded.Split('|');
                if (parts.Length != 2)
                {
                    return (false, string.Empty, "Invalid license structure.");
                }

                string interleaved = parts[0];
                string signatureHex = parts[1];

                // Extract email from interleaved data
                string email;
                try
                {
                    email = DeinterleaveEmail(interleaved);
                }
                catch
                {
                    return (false, string.Empty, "Failed to extract email from license.");
                }

                // Validate email format
                if (string.IsNullOrWhiteSpace(email) || !email.Contains("@"))
                {
                    return (false, string.Empty, "Invalid email in license.");
                }

                // Convert hex signature to bytes
                byte[] signature;
                try
                {
                    signature = HexToBytes(signatureHex);
                }
                catch
                {
                    return (false, string.Empty, "Invalid signature format.");
                }

                // Verify signature is correct length (64 bytes for Ed25519)
                if (signature.Length != 64)
                {
                    return (false, string.Empty, "Invalid signature length.");
                }

                // Convert public key from hex to bytes
                byte[] publicKey = HexToBytes(PUBLIC_KEY_HEX);

                // The message that was signed is the original email (not interleaved)
                byte[] message = Encoding.UTF8.GetBytes(email);

                // Verify the signature using libsodium
                bool isValid = PublicKeyAuth.VerifyDetached(signature, message, publicKey);

                if (isValid)
                {
                    return (true, email, string.Empty);
                }
                else
                {
                    return (false, string.Empty, "License signature verification failed. This license is not valid.");
                }
            }
            catch (Exception ex)
            {
                return (false, string.Empty, $"License validation error: {ex.Message}");
            }
        }

        /// <summary>
        /// Extracts the email from interleaved string
        /// Email is reversed and interleaved using variable gap pattern
        /// </summary>
        private static string DeinterleaveEmail(string interleaved)
        {
            if (string.IsNullOrEmpty(interleaved))
                throw new ArgumentException("Interleaved string cannot be empty");

            // Read length prefix (1 or 2 hex characters)
            char firstChar = interleaved[0];
            int emailLength;
            int startPosition;

            if (interleaved.Length > 1 && IsHexDigit(firstChar) && IsHexDigit(interleaved[1]))
            {
                // Try two-digit length for emails > 15 chars
                string twoDigit = interleaved.Substring(0, 2);
                int potentialLength = Convert.ToInt32(twoDigit, 16);

                // Use two-digit if it's > 15 and reasonable
                if (potentialLength > 15 && potentialLength <= 100)
                {
                    emailLength = potentialLength;
                    startPosition = 2;
                }
                else
                {
                    emailLength = Convert.ToInt32(firstChar.ToString(), 16);
                    startPosition = 1;
                }
            }
            else
            {
                emailLength = Convert.ToInt32(firstChar.ToString(), 16);
                startPosition = 1;
            }

            // Extract characters at gap-pattern positions
            StringBuilder reversedEmail = new StringBuilder();
            int position = startPosition;
            int patternIndex = 0;
            int charsExtracted = 0;

            while (position < interleaved.Length && charsExtracted < emailLength)
            {
                reversedEmail.Append(interleaved[position]);
                charsExtracted++;

                if (charsExtracted < emailLength)
                {
                    position += GapPattern[patternIndex % GapPattern.Length];
                    patternIndex++;
                }
            }

            // Reverse to get original email
            char[] emailArray = reversedEmail.ToString().ToCharArray();
            Array.Reverse(emailArray);
            return new string(emailArray);
        }

        /// <summary>
        /// Checks if character is a valid hex digit
        /// </summary>
        private static bool IsHexDigit(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        /// <summary>
        /// Saves a valid license to the AppData folder
        /// </summary>
        public static bool SaveLicense(string licenseKey)
        {
            try
            {
                // Create directory if it doesn't exist
                if (!Directory.Exists(LicenseDirectory))
                {
                    Directory.CreateDirectory(LicenseDirectory);
                }

                // Save the license key
                File.WriteAllText(LicenseFilePath, licenseKey.Trim());
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Loads the license from AppData if it exists
        /// </summary>
        public static string? LoadLicense()
        {
            try
            {
                if (File.Exists(LicenseFilePath))
                {
                    return File.ReadAllText(LicenseFilePath).Trim();
                }
            }
            catch
            {
                // Ignore errors
            }
            return null;
        }

        /// <summary>
        /// Checks if a license exists
        /// </summary>
        public static bool LicenseExists()
        {
            return File.Exists(LicenseFilePath);
        }

        /// <summary>
        /// Gets the licensed customer email if a valid license exists
        /// </summary>
        public static string? GetLicensedEmail()
        {
            var license = LoadLicense();
            if (string.IsNullOrEmpty(license))
                return null;

            var (isValid, email, _) = ValidateLicense(license);
            return isValid ? email : null;
        }

        /// <summary>
        /// Deletes the stored license (for testing or reset)
        /// </summary>
        public static void DeleteLicense()
        {
            try
            {
                if (File.Exists(LicenseFilePath))
                {
                    File.Delete(LicenseFilePath);
                }
            }
            catch
            {
                // Ignore errors
            }
        }

        /// <summary>
        /// Converts hex string to byte array
        /// </summary>
        private static byte[] HexToBytes(string hex)
        {
            if (hex.Length % 2 != 0)
                throw new ArgumentException("Hex string must have even length");

            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < hex.Length; i += 2)
            {
                bytes[i / 2] = Convert.ToByte(hex.Substring(i, 2), 16);
            }
            return bytes;
        }
    }
}