using System.Text;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class MessageTextTests
    {
        private const string Text = "Grüße, 日本語, Привіт, שלום, €";

        [Theory]
        [InlineData("application/json")]
        [InlineData("application/json; charset=utf-8")]
        [InlineData("application/json; charset=\"utf-8\"")]
        [InlineData("application/json; charset=nonsense")]
        [InlineData("not a content type")]
        [InlineData("")]
        [InlineData(null)]
        public void Text_is_read_as_utf8_unless_the_message_names_another_character_set(string? contentType)
        {
            Assert.Equal(Text, MessageText.Decode(Encoding.UTF8.GetBytes(Text), contentType));
        }

        [Fact]
        public void A_character_set_the_message_names_is_used()
        {
            Assert.Equal("Grüße", MessageText.Decode(Encoding.Latin1.GetBytes("Grüße"), "text/plain; charset=iso-8859-1"));
        }

        [Fact]
        public void Misread_text_is_repaired()
        {
            var misread = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(Text));

            Assert.NotEqual(Text, misread);
            Assert.Equal(Text, MessageText.RepairMisreadUtf8(misread));
        }

        [Theory]
        [InlineData("")]
        [InlineData("plain")]
        [InlineData("Grüße")]
        [InlineData("日本語 Ã¼")]
        public void Text_that_was_read_correctly_is_left_alone(string text)
        {
            Assert.Equal(text, MessageText.RepairMisreadUtf8(text));
        }

        [Fact]
        public void The_json_view_shows_the_characters_and_not_escapes()
        {
            var formatted = MessageText.FormatJson("{\"a\":\"" + Text + "\",\"b\":\"\\u00FC & 'x'\"}");

            Assert.Contains(Text, formatted);
            Assert.Contains("ü & 'x'", formatted);
        }

        [Fact]
        public void Text_that_is_not_json_is_shown_as_it_is()
        {
            Assert.Equal("data: {", MessageText.FormatJson("data: {"));
        }
    }
}
