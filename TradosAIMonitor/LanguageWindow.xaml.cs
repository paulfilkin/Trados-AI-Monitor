using System.Windows;
using System.Windows.Controls;
using TradosAIMonitor.Resources;

namespace TradosAIMonitor
{
    public partial class LanguageWindow : Window
    {
        public bool LanguageChanged { get; private set; } = false;

        public LanguageWindow()
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;
        }

        private void SelectLanguage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string languageCode)
            {
                // Set the language
                LanguageManager.SetLanguage(languageCode);
                LanguageChanged = true;

                // Show confirmation
                LocalMessageBox.Show(
                    Strings.Language_Changed,
                    Strings.Language_Success,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                // Notify user they need to restart
                var result = LocalMessageBox.Show(
                    Strings.Language_RestartPrompt,
                    Strings.Language_RestartTitle,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    // Restart application
                    System.Diagnostics.Process.Start(
                        System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName!);
                    Application.Current.Shutdown();
                }
                else
                {
                    Close();
                }
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
