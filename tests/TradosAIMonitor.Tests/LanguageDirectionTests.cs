using System.Globalization;
using System.Windows;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class LanguageDirectionTests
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

        [Fact]
        public void Message_boxes_follow_the_direction()
        {
            Assert.Equal(MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign, LocalMessageBox.OptionsFor(FlowDirection.RightToLeft));
            Assert.Equal(MessageBoxOptions.None, LocalMessageBox.OptionsFor(FlowDirection.LeftToRight));
        }
    }
}
