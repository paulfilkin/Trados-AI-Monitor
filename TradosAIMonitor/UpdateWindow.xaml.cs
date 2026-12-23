using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;
using TradosAIMonitor.Updates;

namespace TradosAIMonitor
{
    /// <summary>
    /// Offers a newer version. It closes with InstallerPath set only when the installer was downloaded and is genuine.
    /// </summary>
    public partial class UpdateWindow : Window
    {
        private readonly UpdateRelease _release;
        private CancellationTokenSource? _download;

        public UpdateWindow(UpdateRelease release)
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;
            WindowPlacement.OpenOverOwner(this);

            _release = release;
            HeadingText.Text = string.Format(Strings.Update_Heading, release.Version);
            CurrentText.Text = string.Format(Strings.Update_Current, UpdateClient.Default.Current);
            NotesBox.Text = ReleaseNotes.ToPlainText(release.Notes);
            InstallButton.Content = string.Format(Strings.Update_Install, (release.Size / (1024.0 * 1024.0)).ToString("F0"));
            Closing += UpdateWindow_Closing;
        }

        public string? InstallerPath { get; private set; }

        /// <summary>
        /// Shows the offer, and returns the path of the installer when the user chose to install it.
        /// </summary>
        public static string? Offer(Window owner, UpdateRelease release)
        {
            var window = new UpdateWindow(release) { Owner = owner };
            window.ShowDialog();
            return window.InstallerPath;
        }

        private async void InstallButton_Click(object sender, RoutedEventArgs e)
        {
            using var download = new CancellationTokenSource();
            _download = download;
            ShowDownloading(true);
            ErrorText.Visibility = Visibility.Collapsed;
            string? path = null;

            try
            {
                LogManager.Info($"Downloading version {_release.Version}");
                path = await UpdateClient.Default.DownloadAsync(_release, UpdateConfig.DownloadFolder, new Progress<double>(ShowProgress), download.Token);
                LogManager.Info("The installer is genuine");
            }
            catch (OperationCanceledException)
            {
                LogManager.Info("The download was cancelled");
            }
            catch (UpdateException ex)
            {
                LogManager.Warn($"The update was not downloaded: {ex.Problem}, {ex.Message}");
                ErrorText.Text = UpdateText.Of(ex);
                ErrorText.Visibility = Visibility.Visible;
            }

            _download = null;
            ShowDownloading(false);
            if (path != null && !download.IsCancellationRequested)
            {
                InstallerPath = path;
                Close();
            }
        }

        private void UpdateWindow_Closing(object? sender, CancelEventArgs e)
        {
            // Later and the window's own button stop a download first, and close the window the next time
            if (_download != null)
            {
                _download.Cancel();
                e.Cancel = true;
            }
        }

        private void ShowDownloading(bool isDownloading)
        {
            InstallButton.IsEnabled = !isDownloading;
            LaterButton.Content = isDownloading ? Strings.Common_Cancel : Strings.Update_Later;
            ProgressPanel.Visibility = isDownloading ? Visibility.Visible : Visibility.Collapsed;
            ShowProgress(0);
        }

        private void ShowProgress(double part)
        {
            DownloadProgress.Value = part;
            ProgressText.Text = string.Format(Strings.Update_Progress, (int)(part * 100));
        }
    }
}
