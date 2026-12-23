using System.Linq;
using System.Text.RegularExpressions;

namespace TradosAIMonitor.Updates
{
    /// <summary>
    /// The notes of a release are written in Markdown. This makes plain text of the few signs that a changelog uses.
    /// </summary>
    public static class ReleaseNotes
    {
        public static string ToPlainText(string? markdown)
        {
            return string.Join("\n", (markdown ?? "").Replace("\r", "").Split('\n').Select(PlainLine)).Trim();
        }

        private static string PlainLine(string line)
        {
            line = Regex.Replace(line, @"^#+\s+", "");
            line = Regex.Replace(line, @"^(\s*)[-*]\s+", "$1\u2022 ");
            line = Regex.Replace(line, @"\[([^\]]+)\]\((https?://[^)]+)\)", "$1 ($2)");
            return line.Replace("**", "").Replace("`", "").TrimEnd();
        }
    }
}
