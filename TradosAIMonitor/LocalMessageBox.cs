using System.Windows;

namespace TradosAIMonitor
{
    /// <summary>
    /// The standard message box, laid out right to left where the language is.
    /// </summary>
    public static class LocalMessageBox
    {
        public static MessageBoxResult Show(string text, string title, MessageBoxButton buttons, MessageBoxImage image)
        {
            return MessageBox.Show(text, title, buttons, image, MessageBoxResult.None, OptionsFor(LanguageManager.FlowDirection));
        }

        public static MessageBoxOptions OptionsFor(FlowDirection direction)
        {
            return direction == FlowDirection.RightToLeft
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : MessageBoxOptions.None;
        }
    }
}
