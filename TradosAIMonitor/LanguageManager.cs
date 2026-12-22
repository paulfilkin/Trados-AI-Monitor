using System;
using System.Globalization;
using System.IO;
using System.Windows;

namespace TradosAIMonitor
{
    public static class LanguageManager
    {
        private static readonly string ConfigFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TradosAIMonitor",
            "language.txt"
        );

        /// <summary>
        /// Initialize language on application startup
        /// </summary>
        public static void Initialize()
        {
            string? savedLanguage = LoadSavedLanguage();

            if (!string.IsNullOrEmpty(savedLanguage))
            {
                // An earlier version saved Chinese as "zh", which has no translation
                SetLanguage(savedLanguage == "zh" ? "zh-CN" : savedLanguage);
            }
            else
            {
                // Use system language or fall back to English
                SetLanguage(CodeOf(CultureInfo.CurrentUICulture));
            }
        }

        /// <summary>
        /// Set the application language
        /// </summary>
        public static void SetLanguage(string languageCode)
        {
            try
            {
                var culture = new CultureInfo(languageCode);
                CultureInfo.CurrentUICulture = culture;
                // An error on another thread is reported from that thread
                CultureInfo.DefaultThreadCurrentUICulture = culture;
                CultureInfo.CurrentCulture = culture;

                // Save the preference
                SaveLanguage(languageCode);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to set language '{languageCode}': {ex.Message}");
                // Fall back to English
                var fallback = new CultureInfo("en");
                CultureInfo.CurrentUICulture = fallback;
                CultureInfo.CurrentCulture = fallback;
            }
        }

        /// <summary>
        /// Get currently selected language code
        /// </summary>
        public static string GetCurrentLanguage()
        {
            return CodeOf(CultureInfo.CurrentUICulture);
        }

        /// <summary>
        /// The direction the windows are laid out in. WPF does not take it from the language, so each window sets it.
        /// </summary>
        public static FlowDirection FlowDirection => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;

        /// <summary>
        /// The code the translations and the language list use: two letters, except for Chinese
        /// </summary>
        public static string CodeOf(CultureInfo culture)
        {
            var code = culture.TwoLetterISOLanguageName;
            return code == "zh" ? "zh-CN" : code;
        }

        /// <summary>
        /// Save language preference to AppData
        /// </summary>
        private static void SaveLanguage(string languageCode)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ConfigFile)!);
                File.WriteAllText(ConfigFile, languageCode);
            }
            catch
            {
                // Ignore errors
            }
        }

        /// <summary>
        /// Load saved language preference from AppData
        /// </summary>
        private static string? LoadSavedLanguage()
        {
            try
            {
                if (File.Exists(ConfigFile))
                {
                    return File.ReadAllText(ConfigFile).Trim();
                }
            }
            catch
            {
                // Ignore errors
            }
            return null;
        }

        /// <summary>
        /// Get display name for a language code
        /// </summary>
        public static string GetLanguageDisplayName(string languageCode)
        {
            return languageCode.ToLower() switch
            {
                "en" => "English",
                "ar" => "العربية",
                "de" => "Deutsch",
                "es" => "Español",
                "fr" => "Français",
                "he" => "עברית",
                "it" => "Italiano",
                "ja" => "日本語",
                "ko" => "한국어",
                "pt" => "Português",
                "uk" => "Українська",
                "zh-cn" or "zh" => "简体中文",
                _ => languageCode.ToUpper()
            };
        }
    }
}
