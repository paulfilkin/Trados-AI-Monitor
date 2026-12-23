using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using TradosAIMonitor.Resources;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class LanguageTests
    {
        [Theory]
        [InlineData("ar", FlowDirection.RightToLeft)]
        [InlineData("he", FlowDirection.RightToLeft)]
        [InlineData("en", FlowDirection.LeftToRight)]
        [InlineData("de", FlowDirection.LeftToRight)]
        [InlineData("fr", FlowDirection.LeftToRight)]
        [InlineData("es", FlowDirection.LeftToRight)]
        [InlineData("it", FlowDirection.LeftToRight)]
        [InlineData("pt", FlowDirection.LeftToRight)]
        [InlineData("ja", FlowDirection.LeftToRight)]
        [InlineData("zh-CN", FlowDirection.LeftToRight)]
        [InlineData("ko", FlowDirection.LeftToRight)]
        [InlineData("uk", FlowDirection.LeftToRight)]
        public void Arabic_and_Hebrew_are_laid_out_right_to_left(string language, FlowDirection expected)
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = new CultureInfo(language);

                Assert.Equal(expected, LanguageManager.FlowDirection);
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        }

        [Theory]
        [InlineData("zh-CN", "zh-CN")]
        [InlineData("zh", "zh-CN")]
        [InlineData("zh-TW", "zh-CN")]
        [InlineData("de-AT", "de")]
        [InlineData("pt-BR", "pt")]
        [InlineData("en-GB", "en")]
        public void A_culture_has_the_code_of_its_translation(string culture, string expected)
        {
            Assert.Equal(expected, LanguageManager.CodeOf(new CultureInfo(culture)));
        }

        [Theory]
        [InlineData("ar")]
        [InlineData("de")]
        [InlineData("es")]
        [InlineData("fr")]
        [InlineData("he")]
        [InlineData("it")]
        [InlineData("ja")]
        [InlineData("ko")]
        [InlineData("pt")]
        [InlineData("uk")]
        [InlineData("zh-CN")]
        public void A_translation_has_every_text_with_the_same_placeholders(string language)
        {
            var english = TextsOf(CultureInfo.InvariantCulture);
            var translation = TextsOf(new CultureInfo(language));

            Assert.Empty(english.Keys.Except(translation.Keys));
            foreach (var (key, text) in english)
                Assert.True(PlaceholdersOf(text).SequenceEqual(PlaceholdersOf(translation[key])), key);

            // Excel refuses a longer name for a sheet, or one with these characters
            Assert.InRange(translation["Export_SheetName"].Length, 1, 31);
            Assert.Equal(-1, translation["Export_SheetName"].IndexOfAny(@":\/?*[]".ToCharArray()));
        }

        [Theory]
        [InlineData("")]
        [InlineData("ar")]
        [InlineData("de")]
        [InlineData("es")]
        [InlineData("fr")]
        [InlineData("he")]
        [InlineData("it")]
        [InlineData("ja")]
        [InlineData("ko")]
        [InlineData("pt")]
        [InlineData("uk")]
        [InlineData("zh-CN")]
        public void The_texts_name_no_single_provider_and_the_help_has_its_address(string language)
        {
            var texts = TextsOf(new CultureInfo(language));

            Assert.DoesNotContain("OpenAI", texts["About_Description"]);
            Assert.DoesNotContain("OpenAI", texts["Main_StartedTitle"]);
            Assert.DoesNotContain("\n", texts["Main_StartedTitle"]);
            Assert.Equal("multifarious.filkin.com/docs/trados-ai-monitor/overview", texts["About_HelpUrl"]);
        }

        private static Dictionary<string, string> TextsOf(CultureInfo culture)
        {
            return Strings.ResourceManager.GetResourceSet(culture, true, false)!
                .Cast<DictionaryEntry>()
                .Where(entry => entry.Value is string)
                .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);
        }

        private static IEnumerable<string> PlaceholdersOf(string text)
        {
            return Regex.Matches(text, @"\{\d[^}]*\}").Select(match => match.Value).Distinct().Order();
        }

        [Fact]
        public void Message_boxes_follow_the_direction()
        {
            Assert.Equal(MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign, LocalMessageBox.OptionsFor(FlowDirection.RightToLeft));
            Assert.Equal(MessageBoxOptions.None, LocalMessageBox.OptionsFor(FlowDirection.LeftToRight));
        }
    }
}
