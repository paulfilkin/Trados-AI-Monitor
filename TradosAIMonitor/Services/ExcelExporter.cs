using ClosedXML.Excel;
using System.Collections.Generic;
using TradosAIMonitor.Data;
using TradosAIMonitor.Resources;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Writes the recorded calls to an Excel file.
    /// </summary>
    public static class ExcelExporter
    {
        // Excel's own limit. The library refuses a longer text, which would stop the whole export
        public const int LongestCell = 32_767;

        public static void Export(List<ApiCallData> calls, string filePath)
        {
            using (var workbook = new XLWorkbook())
            {
                var worksheet = workbook.Worksheets.Add(Strings.Export_SheetName);

                // Headers
                worksheet.Cell(1, 1).Value = Strings.Export_Ref1;
                worksheet.Cell(1, 2).Value = Strings.Export_Ref2;
                worksheet.Cell(1, 3).Value = Strings.Main_DateTimeColumn;
                worksheet.Cell(1, 4).Value = Strings.Main_ModelColumn;
                worksheet.Cell(1, 5).Value = Strings.Export_PromptTokens;
                worksheet.Cell(1, 6).Value = Strings.Export_CompletionTokens;
                worksheet.Cell(1, 7).Value = Strings.Main_TotalTokens;
                worksheet.Cell(1, 8).Value = Strings.Main_CostColumn;
                worksheet.Cell(1, 9).Value = Strings.Export_CachedTokens;
                worksheet.Cell(1, 10).Value = Strings.Export_CacheWriteTokens;
                worksheet.Cell(1, 11).Value = Strings.Export_ServiceTier;
                worksheet.Cell(1, 12).Value = Strings.Export_Explanation;
                worksheet.Cell(1, 13).Value = Strings.Export_Reason;
                worksheet.Cell(1, 14).Value = Strings.Main_Request;
                worksheet.Cell(1, 15).Value = Strings.Main_Response;

                // Format header row
                var headerRange = worksheet.Range(1, 1, 1, 15);
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Fill.BackgroundColor = XLColor.FromArgb(79, 129, 189);
                headerRange.Style.Font.FontColor = XLColor.White;
                headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

                // Data rows
                int row = 2;
                foreach (var call in calls)
                {
                    worksheet.Cell(row, 1).Value = FitCell(call.Reference1);
                    worksheet.Cell(row, 2).Value = FitCell(call.Reference2);
                    worksheet.Cell(row, 3).Value = call.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
                    worksheet.Cell(row, 4).Value = call.Model;
                    worksheet.Cell(row, 5).Value = call.PromptTokens;
                    worksheet.Cell(row, 6).Value = call.CompletionTokens;
                    worksheet.Cell(row, 7).Value = call.TotalTokens;
                    // Text is left out when Excel adds the column up
                    worksheet.Cell(row, 8).Value = call.IsRefused ? call.RefusedText : call.Cost.HasValue ? call.Cost.Value : Strings.Main_NoPrice;
                    worksheet.Cell(row, 8).Style.NumberFormat.Format = "$0.0000";
                    worksheet.Cell(row, 9).Value = call.CachedTokens;
                    worksheet.Cell(row, 10).Value = call.CacheWriteTokens;
                    worksheet.Cell(row, 11).Value = call.ServiceTier == null ? "" : TierText.Name(call.ServiceTier);
                    worksheet.Cell(row, 12).Value = call.IsExplanation ? Strings.Common_Yes : "";
                    worksheet.Cell(row, 13).Value = call.IsRefused ? FitCell(Refusal.ReasonIn(call.FullResponse) ?? "") : "";
                    worksheet.Cell(row, 14).Value = FitCell(call.FullRequest ?? "");
                    worksheet.Cell(row, 15).Value = FitCell(call.FullResponse ?? "");
                    row++;
                }

                // Auto-fit columns for basic data
                for (int col = 1; col <= 12; col++)
                {
                    worksheet.Column(col).AdjustToContents();
                }

                // Set fixed width for reason/request/response columns
                worksheet.Column(13).Width = 50;
                worksheet.Column(14).Width = 50;
                worksheet.Column(15).Width = 50;

                // Enable text wrapping for reason/request/response
                worksheet.Column(13).Style.Alignment.WrapText = true;
                worksheet.Column(14).Style.Alignment.WrapText = true;
                worksheet.Column(15).Style.Alignment.WrapText = true;

                // Set vertical alignment to top for ALL cells (including header)
                var allCells = worksheet.Range(1, 1, row - 1, 15);
                allCells.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

                // Freeze header row
                worksheet.SheetView.FreezeRows(1);

                workbook.SaveAs(filePath);
            }
        }

        /// <summary>
        /// Cuts a text that is too long for a cell, and says so at the end of it.
        /// </summary>
        public static string FitCell(string text)
        {
            if (text.Length <= LongestCell)
                return text;

            var note = "\n" + string.Format(Strings.Export_TextCut, LongestCell);
            var length = LongestCell - note.Length;

            // A character outside the basic range is a pair, and half of one cannot be saved
            if (char.IsHighSurrogate(text[length - 1]))
                length--;

            return text.Substring(0, length) + note;
        }
    }
}
