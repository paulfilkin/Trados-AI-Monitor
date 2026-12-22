using System.Globalization;
using System.Windows;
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

        [Fact]
        public void Message_boxes_follow_the_direction()
        {
            Assert.Equal(MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign, LocalMessageBox.OptionsFor(FlowDirection.RightToLeft));
            Assert.Equal(MessageBoxOptions.None, LocalMessageBox.OptionsFor(FlowDirection.LeftToRight));
        }
    }
}
