using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using TradosAIMonitor.Data;
using TradosAIMonitor.Proxy;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;
using TradosAIMonitor.Updates;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

namespace TradosAIMonitor
{
    public partial class MainWindow : Window
    {
        private TradosProxyServer? _proxyServer;
        private readonly DatabaseManager _dbManager;
        private readonly ObservableCollection<ApiCallData> _apiCalls;
        private bool _isInitializing = true;
        private bool _isSortChanging = false;
        private bool _isFullScreen = false;
        private UpdateRelease? _newerRelease;

        public MainWindow() : this(new DatabaseManager())
        {
        }

        public MainWindow(DatabaseManager dbManager)
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;
            WindowPlacement.OpenOnPointerMonitor(this);

            _dbManager = dbManager;
            _apiCalls = new ObservableCollection<ApiCallData>();
            ApiCallsDataGrid.ItemsSource = _apiCalls;

            // Handle cell edits for references
            ApiCallsDataGrid.CellEditEnding += ApiCallsDataGrid_CellEditEnding;

            // Set default language selection
            Loaded += MainWindow_Loaded;

            // A price entered since the last run also applies to the calls recorded without one
            new PricingManager(_dbManager).PriceRecordedCalls();

            // Load existing data
            LoadRecentCalls();
            UpdateStatistics();
        }

        private void ExpandButton_Click(object sender, RoutedEventArgs e)
        {
            _isFullScreen = !_isFullScreen;

            if (_isFullScreen)
            {
                // Hide header and stats cards
                HeaderCard.Visibility = Visibility.Collapsed;
                StatsCard.Visibility = Visibility.Collapsed;

                // Update button to show collapse icon
                ExpandButton.ToolTip = Strings.Main_CollapseTooltip;
                ExpandButton.Content = new TextBlock
                {
                    Text = "✕",
                    FontSize = 16,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6B7280"))
                };
            }
            else
            {
                // Show header and stats cards
                HeaderCard.Visibility = Visibility.Visible;
                StatsCard.Visibility = Visibility.Visible;

                // Update button to show expand icon
                ExpandButton.ToolTip = Strings.Main_ExpandTooltip;
                ExpandButton.Content = new TextBlock
                {
                    Text = "⛶",
                    FontSize = 16,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6B7280"))
                };
            }
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Set language ComboBox selection after window is fully loaded
            SetLanguageComboBoxSelection();
            // Initialize details panel with empty state
            ClearDetailsPanel();
            // Restore saved sort order
            RestoreSortOrder();
            // Initialization complete - now allow language change messages
            _isInitializing = false;
        }

        private void RestoreSortOrder()
        {
            try
            {
                var sortColumn = Settings.Default.SortColumn;
                var sortDirection = Settings.Default.SortDirection;

                if (string.IsNullOrEmpty(sortColumn))
                {
                    // Default to Timestamp descending (newest first)
                    sortColumn = "Timestamp";
                    sortDirection = "Descending";
                }

                // Find the column
                DataGridColumn? targetColumn = null;
                foreach (var column in ApiCallsDataGrid.Columns)
                {
                    if (column is DataGridBoundColumn boundColumn)
                    {
                        var binding = boundColumn.Binding as Binding;
                        if (binding?.Path.Path == sortColumn)
                        {
                            targetColumn = column;
                            break;
                        }
                    }
                    // Also check SortMemberPath
                    if (column.SortMemberPath == sortColumn)
                    {
                        targetColumn = column;
                        break;
                    }
                }

                if (targetColumn != null)
                {
                    var direction = sortDirection == "Ascending"
                        ? ListSortDirection.Ascending
                        : ListSortDirection.Descending;

                    // Set the sort direction on the column header
                    targetColumn.SortDirection = direction;

                    // Apply the sort to the collection view
                    var view = CollectionViewSource.GetDefaultView(ApiCallsDataGrid.ItemsSource);
                    view.SortDescriptions.Clear();
                    view.SortDescriptions.Add(new SortDescription(sortColumn, direction));
                }
            }
            catch (Exception ex)
            {
                LogManager.Warn($"Failed to restore sort order: {ex.Message}");
            }
        }

        private void ApiCallsDataGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            if (_isSortChanging) return;

            try
            {
                _isSortChanging = true;

                // Get the column being sorted
                var column = e.Column;
                string sortColumn;

                // Determine the property to sort by
                if (!string.IsNullOrEmpty(column.SortMemberPath))
                {
                    sortColumn = column.SortMemberPath;
                }
                else if (column is DataGridBoundColumn boundColumn && boundColumn.Binding is Binding binding)
                {
                    sortColumn = binding.Path.Path;
                }
                else
                {
                    return;
                }

                // Determine new sort direction
                var newDirection = column.SortDirection == ListSortDirection.Ascending
                    ? ListSortDirection.Descending
                    : ListSortDirection.Ascending;

                // Save to settings
                Settings.Default.SortColumn = sortColumn;
                Settings.Default.SortDirection = newDirection == ListSortDirection.Ascending ? "Ascending" : "Descending";
                Settings.Default.Save();

                // Apply sort manually
                e.Handled = true;
                column.SortDirection = newDirection;

                var view = CollectionViewSource.GetDefaultView(ApiCallsDataGrid.ItemsSource);
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(new SortDescription(sortColumn, newDirection));
            }
            finally
            {
                _isSortChanging = false;
            }
        }

        private void SetLanguageComboBoxSelection()
        {
            string currentLanguage = LanguageManager.GetCurrentLanguage();

            // Find the ComboBox in the visual tree
            var comboBox = FindVisualChild<ComboBox>(this);
            if (comboBox != null)
            {
                foreach (ComboBoxItem item in comboBox.Items)
                {
                    if (item.Tag?.ToString() == currentLanguage)
                    {
                        comboBox.SelectedItem = item;
                        break;
                    }
                }

                // If no match found, default to first item (English)
                if (comboBox.SelectedItem == null && comboBox.Items.Count > 0)
                {
                    comboBox.SelectedIndex = 0;
                }
            }
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typedChild)
                    return typedChild;

                var result = FindVisualChild<T>(child);
                if (result != null)
                    return result;
            }
            return null;
        }

        private void LoadRecentCalls()
        {
            var recentCalls = _dbManager.GetRecentCalls(100);
            _apiCalls.Clear();
            foreach (var call in recentCalls)
            {
                _apiCalls.Add(call);
            }
        }

        private void UpdateStatistics()
        {
            var (totalCalls, totalTokens, totalCost, callsWithoutPrice, refusedCalls) = _dbManager.GetStatistics();

            TotalCallsText.Text = totalCalls.ToString("N0");
            TotalTokensText.Text = totalTokens.ToString("N0");

            // The total and the average cover only the calls whose cost is known, and a refused call has none
            int callsWithCost = totalCalls - callsWithoutPrice - refusedCalls;
            bool nothingHasCost = callsWithoutPrice > 0 && callsWithCost == 0;
            TotalCostText.Text = CostText(nothingHasCost ? null : totalCost);
            AvgCostText.Text = CostText(nothingHasCost ? null : callsWithCost > 0 ? totalCost / callsWithCost : 0);

            var (explanations, explanationCost) = _dbManager.GetExplanationStatistics();
            ExplanationShareText.Text = string.Format(Strings.Main_ExplanationShare, explanations, CostText(explanationCost));
            ExplanationShareText.Visibility = explanations > 0 ? Visibility.Visible : Visibility.Collapsed;

            RefusedCallsText.Text = string.Format(Strings.Main_RefusedCalls, refusedCalls);
            RefusedCallsText.Visibility = refusedCalls > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (callsWithoutPrice > 0)
            {
                var models = _dbManager.GetCallsWithoutPrice().Select(call => call.Model).Distinct().OrderBy(model => model);
                MissingPriceText.Text = string.Format(Strings.Main_CallsWithoutPrice, callsWithoutPrice, string.Join(", ", models));
                MissingPriceText.Visibility = Visibility.Visible;
            }
            else
            {
                MissingPriceText.Visibility = Visibility.Collapsed;
            }
        }

        private static string CostText(double? cost)
        {
            return cost.HasValue ? $"${cost.Value:F4}" : Strings.Main_NoPrice;
        }

        private void StartStopButton_Click(object sender, RoutedEventArgs e)
        {
            if (_proxyServer == null || !_proxyServer.IsRunning)
            {
                StartProxy();
            }
            else
            {
                StopProxy();
            }
        }

        private void StartProxy()
        {
            LogManager.Info("StartProxy() called");
            try
            {
                var certificate = MonitorCertificate.LoadOrCreate();
                AskToTrust(certificate);

                LogManager.Info("Creating TradosProxyServer");
                _proxyServer = new TradosProxyServer(_dbManager, certificate);

                LogManager.Info("Attaching ApiCallLogged event");
                _proxyServer.ApiCallLogged += OnApiCallLogged;

                LogManager.Info("Calling _proxyServer.Start()");
                _proxyServer.Start();

                // Only now that the new one works
                TrustedCertificates.RemoveEarlier(certificate);

                LogManager.Info("Updating UI");
                // Update UI
                ProxyStatusText.Text = Strings.Main_StatusRunning;
                ProxyStatusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
                StartStopButton.Content = Strings.Main_StopMonitoring;
                StartStopButton.Style = (Style)FindResource("DangerButton");

                LogManager.Info("Showing success message");
                LocalMessageBox.Show(
                    Strings.Main_StartedMessage,
                    Strings.Main_StartedTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                LogManager.Info("StartProxy() completed successfully");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "StartProxy() failed");
                LocalMessageBox.Show(
                    string.Format(Strings.Main_StartError, ex.Message),
                    Strings.Common_Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        // Windows' own questions don't say what the certificate is for, so the application explains them first
        private static void AskToTrust(X509Certificate2 certificate)
        {
            var isTrusted = TrustedCertificates.Contains(certificate);
            var messages = new List<string>();
            if (!isTrusted)
                messages.Add(Strings.Certificate_TrustMessage);
            if (TrustedCertificates.HasEarlier(certificate))
                messages.Add(Strings.Certificate_RemoveMessage);

            if (messages.Count > 0)
            {
                LocalMessageBox.Show(
                    string.Join(Environment.NewLine + Environment.NewLine, messages),
                    Strings.App_Title,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            if (!isTrusted)
                TrustedCertificates.Add(certificate);
        }

        /// <summary>
        /// Returns false if the user's own proxy settings could not be restored.
        /// </summary>
        private bool StopProxy()
        {
            LogManager.Info("StopProxy() called");
            var isRestored = true;

            if (_proxyServer != null)
            {
                LogManager.Info("StopProxy: Detaching event");
                _proxyServer.ApiCallLogged -= OnApiCallLogged;

                LogManager.Info("StopProxy: Calling _proxyServer.Stop()");
                var restored = _proxyServer.Stop();
                _proxyServer = null;
                isRestored = restored;

                LogManager.Info("StopProxy: Updating UI");
                // Update UI
                ProxyStatusText.Text = Strings.Main_StatusStopped;
                ProxyStatusText.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
                StartStopButton.Content = Strings.Main_StartMonitoring;
                StartStopButton.Style = (Style)FindResource("ModernButton");

                if (!restored)
                {
                    LocalMessageBox.Show(
                        Strings.Main_ProxyRestoreError,
                        Strings.Common_Error,
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }

                LogManager.Info("StopProxy() completed");
            }
            else
            {
                LogManager.Info("StopProxy: _proxyServer is null, nothing to stop");
            }

            return isRestored;
        }

        private void OnApiCallLogged(object? sender, ApiCallLoggedEventArgs e)
        {
            // Update UI on the UI thread
            Dispatcher.Invoke(() => AddCall(e.CallData));
        }

        private void AddCall(ApiCallData call)
        {
            // Add to bottom of list
            _apiCalls.Add(call);

            // Keep only last 100 items in UI
            while (_apiCalls.Count > 100)
            {
                _apiCalls.RemoveAt(0);
            }

            // Update statistics
            UpdateStatistics();
        }

        private void ApiCallsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ApiCallsDataGrid.SelectedItem is ApiCallData selectedCall)
            {
                UpdateDetailsPanel(selectedCall);
            }
            else
            {
                ClearDetailsPanel();
            }
        }

        private void UpdateDetailsPanel(ApiCallData callData)
        {
            // If FullRequest/FullResponse are already loaded, use them
            // Otherwise, load from database on-demand
            if (string.IsNullOrEmpty(callData.FullRequest) || string.IsNullOrEmpty(callData.FullResponse))
            {
                var fullCallData = _dbManager.GetCallById(callData.Id);
                if (fullCallData != null)
                {
                    callData.FullRequest = fullCallData.FullRequest;
                    callData.FullResponse = fullCallData.FullResponse;
                }
            }

            // Update metadata
            DetailTimeText.Text = callData.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
            DetailModelText.Text = callData.ModelText;
            DetailPromptTokensText.Text = string.Format(Strings.Main_TokenCount, callData.PromptTokens);
            DetailCachedTokensText.Text = string.Format(Strings.Main_TokenCount, callData.CachedTokens);
            DetailCacheWriteTokensText.Text = string.Format(Strings.Main_TokenCount, callData.CacheWriteTokens);
            DetailServiceTierText.Text = callData.ServiceTier == null ? "-" : TierText.Name(callData.ServiceTier);
            DetailCompletionTokensText.Text = string.Format(Strings.Main_TokenCount, callData.CompletionTokens);
            DetailTotalTokensText.Text = string.Format(Strings.Main_TokenCount, callData.TotalTokens);
            DetailCostText.Text = callData.IsRefused ? callData.RefusedText : CostText(callData.Cost);
            ShowReason(callData);

            // Format and display JSON
            RequestTextBox.Text = FormatJson(callData.FullRequest ?? "");
            ResponseTextBox.Text = FormatJson(callData.FullResponse ?? "");
        }

        private void ShowReason(ApiCallData call)
        {
            DetailReasonRow.Visibility = call.IsRefused ? Visibility.Visible : Visibility.Collapsed;
            var reason = call.IsRefused ? Refusal.ReasonIn(call.FullResponse) : null;
            // One line, because the default window has little room below it. The tooltip has the whole reason
            DetailReasonText.Text = reason == null ? "-" : string.Join(" ", reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            DetailReasonText.ToolTip = reason;
        }

        private void ClearDetailsPanel()
        {
            DetailReasonRow.Visibility = Visibility.Collapsed;
            DetailTimeText.Text = "-";
            DetailModelText.Text = "-";
            DetailPromptTokensText.Text = "-";
            DetailCachedTokensText.Text = "-";
            DetailCacheWriteTokensText.Text = "-";
            DetailServiceTierText.Text = "-";
            DetailCompletionTokensText.Text = "-";
            DetailTotalTokensText.Text = "-";
            DetailCostText.Text = "-";
            RequestTextBox.Text = Strings.Main_SelectCallPrompt;
            ResponseTextBox.Text = "";
        }

        private string FormatJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return Strings.Main_NoDataAvailable;

            return MessageText.FormatJson(json); // Returns raw if formatting fails
        }

        private void CopyRequestButton_Click(object sender, RoutedEventArgs e)
        {
            CopyToClipboard(RequestTextBox.Text);
        }

        private void CopyResponseButton_Click(object sender, RoutedEventArgs e)
        {
            CopyToClipboard(ResponseTextBox.Text);
        }

        private void CopyToClipboard(string text)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    Clipboard.SetText(text);
                }
            }
            catch (Exception ex)
            {
                LocalMessageBox.Show(
                    string.Format(Strings.Main_CopyError, ex.Message),
                    Strings.Common_Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ExplainButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Get current selection
                if (ApiCallsDataGrid.SelectedItem == null)
                {
                    LocalMessageBox.Show(
                        Strings.Main_NoSelectionMessage,
                        Strings.Main_NoSelectionTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                var selectedCall = (ApiCallData)ApiCallsDataGrid.SelectedItem;

                // It has no tokens or cost to explain, and the explanation would have to be paid for
                if (selectedCall.IsRefused)
                {
                    LocalMessageBox.Show(
                        Strings.Main_RefusedNotExplained,
                        selectedCall.RefusedText,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                // Get settings
                var settings = _dbManager.GetAppSettings();
                var provider = Provider.WithId(settings.ExplainProviderId);
                var account = settings.ExplainAccount;

                // No part of the key goes in the log: users send their logs when they ask for support
                LogManager.Info($"{provider.Name} API key: {(string.IsNullOrWhiteSpace(account.ApiKey) ? "not entered" : "entered")}");

                if (string.IsNullOrWhiteSpace(account.ApiKey))
                {
                    LocalMessageBox.Show(
                        string.Format(Strings.Main_ApiKeyRequired, provider.Name),
                        Strings.Main_ApiKeyRequiredTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                if (string.IsNullOrWhiteSpace(account.Model))
                {
                    LocalMessageBox.Show(
                        Strings.Main_ModelRequired,
                        Strings.Main_ModelRequiredTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                if (string.IsNullOrWhiteSpace(settings.ExplanationPrompt))
                {
                    LocalMessageBox.Show(
                        Strings.Main_PromptRequired,
                        Strings.Main_PromptRequiredTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                // Get the rates the call was charged at (unknown if the model or its tier has no price)
                var rates = _dbManager.GetPrices().Find(selectedCall.ProviderId, selectedCall.Model)?.RatesFor(selectedCall.Usage);

                if (rates == null)
                {
                    LogManager.Info($"No pricing found for model '{selectedCall.Model}', so its rates are unknown");
                }

                // Create and configure window
                var loadingWindow = new ExplanationWindow(Strings.Explanation_Generating);
                loadingWindow.Owner = this;

                // Start API call when window is loaded
                loadingWindow.Loaded += async (s, args) =>
                {
                    try
                    {
                        LogManager.Info("MainWindow: Window loaded, starting API call");

                        // Call the AI that the user chose
                        var explainer = new CallExplainer(provider, account.ApiKey, account.Model, _dbManager);

                        var result = await explainer.ExplainTokenUsageAsync(
                            settings.ExplanationPrompt,
                            selectedCall,
                            rates);

                        LogManager.Info("MainWindow: About to update TextBox");

                        // Update window - we're already on UI thread
                        loadingWindow.ExplanationTextBox.Text = result.Text;

                        if (result.RecordedCall != null)
                            AddCall(result.RecordedCall);

                        // Set cost summary
                        if (result.TotalTokens > 0)
                        {
                            loadingWindow.CostSummaryTextBlock.Text =
                                string.Format(
                                    Strings.Explanation_Usage,
                                    result.TotalTokens,
                                    result.PromptTokens,
                                    result.CompletionTokens,
                                    result.Cost.HasValue ? $"${result.Cost:F5}" : Strings.Main_NoPrice);
                        }

                        // Force the ScrollViewer to update
                        if (loadingWindow.ExplanationTextBox.Parent is ScrollViewer scrollViewer)
                        {
                            scrollViewer.ScrollToTop();
                            scrollViewer.UpdateLayout();
                        }
                        loadingWindow.ExplanationTextBox.UpdateLayout();

                        LogManager.Info($"MainWindow: TextBox updated successfully. Length: {loadingWindow.ExplanationTextBox.Text.Length}");
                    }
                    catch (Exception apiEx)
                    {
                        LogManager.Error(apiEx, "MainWindow: Explain failed");
                        loadingWindow.ExplanationTextBox.Text = string.Format(Strings.Explanation_Error, apiEx.Message);
                    }
                };

                // Show as modal dialog - this keeps window open
                loadingWindow.ShowDialog();

                LogManager.Info("MainWindow: ShowDialog returned");
            }
            catch (Exception ex)
            {
                LocalMessageBox.Show(
                    string.Format(Strings.Explanation_Error, ex.Message),
                    Strings.Common_Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var aboutWindow = new AboutWindow
            {
                Owner = this
            };
            aboutWindow.ShowDialog();
        }

        /// <summary>
        /// Looks for a newer version at startup. A failure is only logged, because the user did not ask.
        /// </summary>
        public async Task CheckForUpdatesAsync()
        {
            try
            {
                UpdateClient.DeleteDownloads(UpdateConfig.DownloadFolder);
                if (!_dbManager.GetAppSettings().CheckForUpdates)
                    return;

                var release = await UpdateClient.Default.FindNewerAsync();
                LogManager.Info(release == null ? "No newer version" : $"Version {release.Version} is available");
                if (release != null)
                    ShowUpdateNotice(release);
            }
            catch (UpdateException ex)
            {
                LogManager.Warn($"The check for updates failed: {ex.Problem}, {ex.Message}");
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error checking for updates");
            }
        }

        private void ShowUpdateNotice(UpdateRelease release)
        {
            _newerRelease = release;
            UpdateNoticeText.Text = string.Format(Strings.Update_Notice, release.Version);
            AutomationProperties.SetName(UpdateNotice, UpdateNoticeText.Text);
            UpdateNotice.Visibility = Visibility.Visible;
        }

        private void UpdateNotice_Click(object sender, RoutedEventArgs e)
        {
            if (_newerRelease != null && UpdateWindow.Offer(this, _newerRelease) is { } installerPath)
                Install(installerPath);
        }

        /// <summary>
        /// Closes the application, which then starts the installer. Returns false when it stays open.
        /// </summary>
        private bool Install(string installerPath)
        {
            var app = (App)Application.Current;
            if (app.IsAnotherCopyRunning())
            {
                LocalMessageBox.Show(Strings.Update_OtherCopy, Strings.Update_Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            // It has told the user when the proxy could not be restored
            if (!StopProxy())
                return false;

            app.InstallerPath = installerPath;
            Close();
            return true;
        }

        private void SettingsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var settingsWindow = new SettingsWindow(_dbManager)
            {
                Owner = this
            };
            settingsWindow.ShowDialog();

            if (settingsWindow.NewerRelease != null)
                ShowUpdateNotice(settingsWindow.NewerRelease);
            if (settingsWindow.InstallerPath != null && Install(settingsWindow.InstallerPath))
                return;

            // Refresh data after settings change in case costs need recalculating
            LoadRecentCalls();
            UpdateStatistics();
        }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Don't show message during initialization
            if (_isInitializing)
                return;

            if (sender is ComboBox comboBox &&
                comboBox.SelectedItem is ComboBoxItem item &&
                item.Tag is string languageCode)
            {
                LanguageManager.SetLanguage(languageCode);

                var result = LocalMessageBox.Show(
                    Strings.Main_LanguageRestartMessage,
                    Strings.Main_LanguageRestartTitle,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    // Restart the application
                    System.Diagnostics.Process.Start(System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName!);
                    Application.Current.Shutdown();
                }
            }
        }

        private void ApiCallsDataGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction == DataGridEditAction.Commit)
            {
                if (e.EditingElement is TextBox textBox && e.Row.Item is ApiCallData callData)
                {
                    // Get the column that was edited
                    var column = e.Column as DataGridTextColumn;
                    var binding = column?.Binding as System.Windows.Data.Binding;
                    var propertyName = binding?.Path.Path;

                    // Get the new value from the TextBox
                    var newValue = textBox.Text;

                    // Update the data object immediately
                    if (propertyName == "Reference1")
                    {
                        callData.Reference1 = newValue;
                    }
                    else if (propertyName == "Reference2")
                    {
                        callData.Reference2 = newValue;
                    }

                    // Save to database after a short delay to ensure binding completes
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _dbManager.UpdateReference(callData.Id, callData.Reference1, callData.Reference2);
                    }), System.Windows.Threading.DispatcherPriority.Background);
                }
            }
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var saveDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = $"{Strings.Export_ExcelFiles} (*.xlsx)|*.xlsx|{Strings.Export_AllFiles} (*.*)|*.*",
                    FileName = $"TradosAI_Export_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx",
                    DefaultExt = ".xlsx"
                };

                if (saveDialog.ShowDialog() == true)
                {
                    // Get ALL calls from database (not just the 100 in UI)
                    var allCalls = _dbManager.GetAllCalls();

                    ExcelExporter.Export(allCalls, saveDialog.FileName);

                    LocalMessageBox.Show(
                        string.Format(Strings.Export_Complete, allCalls.Count, saveDialog.FileName),
                        Strings.Export_CompleteTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                LocalMessageBox.Show(
                    string.Format(Strings.Export_Error, ex.Message),
                    Strings.Common_Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            var result = LocalMessageBox.Show(
                Strings.Main_ResetConfirm,
                Strings.Main_ResetConfirmTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                // Clear database
                _dbManager.ClearAllData();

                // Clear UI
                _apiCalls.Clear();
                UpdateStatistics();
                ClearDetailsPanel();

                LocalMessageBox.Show(
                    Strings.Main_ResetComplete,
                    Strings.Settings_ResetCompleteTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }
    }
}