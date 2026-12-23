using System.Linq;
using System.Windows;

namespace TradosAIMonitor
{
    /// <summary>
    /// The standard message box, laid out right to left where the language is, on the same screen as the application.
    /// </summary>
    public static class LocalMessageBox
    {
        public static MessageBoxResult Show(string text, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult = MessageBoxResult.None)
        {
            var options = OptionsFor(LanguageManager.FlowDirection);
            return FindOwner() is { } owner
                ? MessageBox.Show(owner, text, title, buttons, image, defaultResult, options)
                : MessageBox.Show(text, title, buttons, image, defaultResult, options);
        }

        // After a question from Windows itself none of the application's windows is active,
        // and a message without an owner then opens on the main screen, wherever the application is
        private static Window? FindOwner()
        {
            if (Application.Current is not { } application || !application.CheckAccess())
                return null;

            var visible = application.Windows.Cast<Window>().Where(window => window.IsVisible).ToList();
            return visible.FirstOrDefault(window => window.IsActive) ?? visible.LastOrDefault();
        }

        public static MessageBoxOptions OptionsFor(FlowDirection direction)
        {
            return direction == FlowDirection.RightToLeft
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : MessageBoxOptions.None;
        }
    }
}
