using ClosedXML.Excel;
using System;
using System.IO;
using TradosAIMonitor.Data;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ExcelExporterTests
    {
        [Fact]
        public void Every_call_is_exported_whatever_its_length_or_price()
        {
            var path = Path.Combine(Path.GetTempPath(), $"TradosAIMonitorTests_{Guid.NewGuid():N}.xlsx");
            try
            {
                ExcelExporter.Export(
                    new()
                    {
                        new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "gpt-4o", Cost = 0.25, CachedTokens = 30, CacheWriteTokens = 70, ServiceTier = "flex", IsExplanation = true, FullRequest = "Grüße", FullResponse = "short" },
                        new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "no-such-model", Cost = null, FullRequest = new string('x', 100_000), FullResponse = "" },
                        new ApiCallData { ProviderId = Provider.OpenAI.Id, Model = "gpt-4o", IsRefused = true, StatusCode = 429, FullResponse = "{\"error\":{\"message\":\"Too many requests\"}}" }
                    },
                    path);

                using var workbook = new XLWorkbook(path);
                var sheet = workbook.Worksheet(1);
                Assert.Equal(0.25, sheet.Cell(2, 8).GetDouble());
                Assert.Equal((Strings.Export_CachedTokens, Strings.Export_CacheWriteTokens), (sheet.Cell(1, 9).GetString(), sheet.Cell(1, 10).GetString()));
                Assert.Equal((30.0, 70.0, Strings.Tier_Flex), (sheet.Cell(2, 9).GetDouble(), sheet.Cell(2, 10).GetDouble(), sheet.Cell(2, 11).GetString()));
                Assert.Equal((0.0, ""), (sheet.Cell(3, 9).GetDouble(), sheet.Cell(3, 11).GetString()));
                Assert.Equal(("Grüße", "short"), (sheet.Cell(2, 14).GetString(), sheet.Cell(2, 15).GetString()));
                Assert.Equal((Strings.Common_Yes, ""), (sheet.Cell(2, 12).GetString(), sheet.Cell(3, 12).GetString()));
                Assert.Equal(Strings.Main_NoPrice, sheet.Cell(3, 8).GetString());
                Assert.EndsWith(string.Format(Strings.Export_TextCut, 32_767), sheet.Cell(3, 14).GetString());
                Assert.Equal((Strings.Export_Reason, "", "Too many requests"), (sheet.Cell(1, 13).GetString(), sheet.Cell(3, 13).GetString(), sheet.Cell(4, 13).GetString()));
                // Text, so that Excel leaves it out of a sum or an average
                Assert.Equal((XLDataType.Text, string.Format(Strings.Main_RefusedStatus, 429)), (sheet.Cell(4, 8).DataType, sheet.Cell(4, 8).GetString()));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void A_text_that_fits_is_not_cut()
        {
            var text = new string('x', ExcelExporter.LongestCell);

            Assert.Equal(text, ExcelExporter.FitCell(text));
        }

        [Theory]
        [InlineData("")]
        [InlineData("x")]
        public void A_cut_never_leaves_half_a_character(string start)
        {
            var text = start + string.Concat(System.Linq.Enumerable.Repeat("😀", 20_000));

            var cut = ExcelExporter.FitCell(text);

            Assert.True(cut.Length <= ExcelExporter.LongestCell);
            Assert.False(char.IsHighSurrogate(cut[cut.IndexOf('\n') - 1]));
        }
    }
}
