using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;
using TradosAIMonitor.Resources;

namespace TradosAIMonitor
{
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;

            // The height follows the text. On a screen too small for it, the text scrolls
            MaxHeight = SystemParameters.WorkArea.Height;
            LoadAboutInfo();
        }

        private void LoadAboutInfo()
        {
            // Get version from assembly
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            VersionText.Text = string.Format(Strings.About_Version,
                version?.Major ?? 1,
                version?.Minor ?? 0,
                version?.Build ?? 0);

            // Set copyright year dynamically
            CopyrightText.Text = string.Format(Strings.About_Copyright, DateTime.Now.Year);
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            // Open the help or support URL in default browser
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = e.Uri.AbsoluteUri,
                    UseShellExecute = true
                });
                e.Handled = true;
            }
            catch (Exception ex)
            {
                LocalMessageBox.Show(
                    string.Format(Strings.About_BrowserError, ex.Message),
                    Strings.About_Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}