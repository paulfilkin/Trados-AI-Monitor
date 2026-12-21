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

            // Get license info
            var licensedEmail = LicenseValidator.GetLicensedEmail();

            if (!string.IsNullOrEmpty(licensedEmail))
            {
                // Valid license exists
                EmailRun.Text = licensedEmail;
                LicenseStatusText.Text = Strings.About_Licensed;
                LicenseStatusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            }
            else
            {
                // No valid license (shouldn't happen if app is running, but just in case)
                EmailRun.Text = Strings.About_NotRegistered;
                LicenseStatusText.Text = Strings.About_Unlicensed;
                LicenseStatusText.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
            }

            // Set copyright year dynamically
            CopyrightText.Text = string.Format(Strings.About_Copyright, DateTime.Now.Year);
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            // Open the support URL in default browser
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
                MessageBox.Show(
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