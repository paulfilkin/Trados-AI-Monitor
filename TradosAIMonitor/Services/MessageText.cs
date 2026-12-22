using System;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Turns the bytes of a request or a response into text, and lays the text out for reading.
    /// </summary>
    public static class MessageText
    {
        private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

        private static readonly JsonSerializerOptions ReadableJson = new()
        {
            WriteIndented = true,
            // The default writes every character outside plain English as an escape such as \u00FC.
            // The text goes in a text box, never in a web page, so nothing has to be escaped for safety.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>
        /// JSON is UTF-8 unless the message says otherwise. The proxy library assumes ISO-8859-1 instead.
        /// </summary>
        public static string Decode(byte[] body, string? contentType)
        {
            return EncodingFrom(contentType).GetString(body);
        }

        private static Encoding EncodingFrom(string? contentType)
        {
            if (MediaTypeHeaderValue.TryParse(contentType, out var mediaType) &&
                !string.IsNullOrEmpty(mediaType.CharSet))
            {
                try
                {
                    return Encoding.GetEncoding(mediaType.CharSet.Trim('"'));
                }
                catch (ArgumentException)
                {
                    // Not a character set that .NET knows
                }
            }

            return Encoding.UTF8;
        }

        /// <summary>
        /// Undoes UTF-8 that was read as ISO-8859-1. Returns the text unchanged if that is not what happened to it.
        /// </summary>
        public static string RepairMisreadUtf8(string text)
        {
            var hasHighCharacter = false;
            foreach (var character in text)
            {
                if (character > 0xFF)
                    return text;
                if (character > 0x7F)
                    hasHighCharacter = true;
            }

            if (!hasHighCharacter)
                return text;

            try
            {
                return StrictUtf8.GetString(Encoding.Latin1.GetBytes(text));
            }
            catch (DecoderFallbackException)
            {
                return text;
            }
        }

        /// <summary>
        /// Indents JSON for reading. Returns the text as it is if it is not JSON.
        /// </summary>
        public static string FormatJson(string json)
        {
            try
            {
                using var document = JsonDocument.Parse(json);
                return JsonSerializer.Serialize(document, ReadableJson);
            }
            catch (JsonException)
            {
                return json;
            }
        }
    }
}
