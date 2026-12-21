using System;
using System.Windows;
using TradosAIMonitor.Resources;

namespace TradosAIMonitor
{
    public partial class LicenseWindow : Window
    {
        public bool LicenseActivated { get; private set; } = false;
        private bool _userRequestedExit = false;

        public LicenseWindow()
        {
            InitializeComponent();
            LicenseKeyTextBox.Focus();

            // Disable activate button until text is entered
            ActivateButton.IsEnabled = false;
            LicenseKeyTextBox.TextChanged += LicenseKeyTextBox_TextChanged;
        }

        private void LicenseKeyTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            // Enable/disable activate button based on whether text exists
            ActivateButton.IsEnabled = !string.IsNullOrWhiteSpace(LicenseKeyTextBox.Text);

            // Hide error when user starts typing
            ErrorBorder.Visibility = Visibility.Collapsed;
        }

        private void ActivateButton_Click(object sender, RoutedEventArgs e)
        {
            // Hide any previous error
            ErrorBorder.Visibility = Visibility.Collapsed;

            // Get the license key (we know it's not empty due to button being disabled)
            var licenseKey = LicenseKeyTextBox.Text.Trim();

            // Disable button during validation
            ActivateButton.IsEnabled = false;
            ActivateButton.Content = Strings.License_Validating;

            try
            {
                // Validate the license
                var (isValid, email, errorMessage) = LicenseValidator.ValidateLicense(licenseKey);

                if (isValid)
                {
                    // Save the license
                    if (LicenseValidator.SaveLicense(licenseKey))
                    {
                        // Show success message
                        MessageBox.Show(
                            string.Format(Strings.License_SuccessMessage, email),
                            Strings.License_SuccessTitle,
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);

                        LicenseActivated = true;
                        DialogResult = true;
                        Close();
                    }
                    else
                    {
                        ShowError(Strings.License_SaveFailed);
                    }
                }
                else
                {
                    // Show validation error
                    ShowError(errorMessage);
                }
            }
            catch (Exception ex)
            {
                ShowError(string.Format(Strings.License_UnexpectedError, ex.Message));
            }
            finally
            {
                // Re-enable button
                ActivateButton.IsEnabled = true;
                ActivateButton.Content = Strings.License_Activate;
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                Strings.License_ExitConfirm,
                Strings.License_ExitTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                _userRequestedExit = true;
                LicenseActivated = false;
                Application.Current.Shutdown();
            }
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorBorder.Visibility = Visibility.Visible;
        }

        // Prevent closing the window without activation (unless shutting down)
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // If license was activated, allow closing normally
            if (LicenseActivated)
            {
                base.OnClosing(e);
                return;
            }

            // If user explicitly clicked Exit button, allow closing
            if (_userRequestedExit)
            {
                base.OnClosing(e);
                return;
            }

            // If user tries to close window (X button) without activating, confirm
            e.Cancel = true;
            var result = MessageBox.Show(
                Strings.License_CloseConfirm,
                Strings.License_Required,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                _userRequestedExit = true;
                Application.Current.Shutdown();
            }
        }
    }
}