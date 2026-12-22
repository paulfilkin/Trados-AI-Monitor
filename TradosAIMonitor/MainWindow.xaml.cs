using ClosedXML.Excel;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using TradosAIMonitor.Data;
using TradosAIMonitor.Proxy;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;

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
                ExpandButton.ToolTip = "Exit full screen";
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
                ExpandButton.ToolTip = "Expand to full screen";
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
            var (totalCalls, totalTokens, totalCost, callsWithoutPrice) = _dbManager.GetStatistics();

            TotalCallsText.Text = totalCalls.ToString("N0");
            TotalTokensText.Text = totalTokens.ToString("N0");

            // The total and the average cover only the calls whose cost is known
            int callsWithCost = totalCalls - callsWithoutPrice;
            bool nothingHasCost = callsWithoutPrice > 0 && callsWithCost == 0;
            TotalCostText.Text = CostText(nothingHasCost ? null : totalCost);
            AvgCostText.Text = CostText(nothingHasCost ? null : callsWithCost > 0 ? totalCost / callsWithCost : 0);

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
                LogManager.Info("Creating TradosProxyServer");
                _proxyServer = new TradosProxyServer(_dbManager);

                LogManager.Info("Attaching ApiCallLogged event");
                _proxyServer.ApiCallLogged += OnApiCallLogged;

                LogManager.Info("Calling _proxyServer.Start()");
                _proxyServer.Start();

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

        private void StopProxy()
        {
            LogManager.Info("StopProxy() called");

            if (_proxyServer != null)
            {
                LogManager.Info("StopProxy: Detaching event");
                _proxyServer.ApiCallLogged -= OnApiCallLogged;

                LogManager.Info("StopProxy: Calling _proxyServer.Stop()");
                var restored = _proxyServer.Stop();
                _proxyServer = null;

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
        }

        private void OnApiCallLogged(object? sender, ApiCallLoggedEventArgs e)
        {
            // Update UI on the UI thread
            Dispatcher.Invoke(() =>
            {
                // Add to bottom of list
                _apiCalls.Add(e.CallData);

                // Keep only last 100 items in UI
                while (_apiCalls.Count > 100)
                {
                    _apiCalls.RemoveAt(0);
                }

                // Update statistics
                UpdateStatistics();
            });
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
            DetailModelText.Text = callData.Model;
            DetailPromptTokensText.Text = $"{callData.PromptTokens:N0} tokens";
            DetailCachedTokensText.Text = $"{callData.CachedTokens:N0} tokens";
            DetailCompletionTokensText.Text = $"{callData.CompletionTokens:N0} tokens";
            DetailTotalTokensText.Text = $"{callData.TotalTokens:N0} tokens";
            DetailCostText.Text = CostText(callData.Cost);

            // Format and display JSON
            RequestTextBox.Text = FormatJson(callData.FullRequest ?? "");
            ResponseTextBox.Text = FormatJson(callData.FullResponse ?? "");
        }

        private void ClearDetailsPanel()
        {
            DetailTimeText.Text = "-";
            DetailModelText.Text = "-";
            DetailPromptTokensText.Text = "-";
            DetailCachedTokensText.Text = "-";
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
            CopyToClipboard(RequestTextBox.Text, "Request");
        }

        private void CopyResponseButton_Click(object sender, RoutedEventArgs e)
        {
            CopyToClipboard(ResponseTextBox.Text, "Response");
        }

        private void CopyToClipboard(string text, string dataType)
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
                    $"Failed to copy {dataType}:\n\n{ex.Message}",
                    "Copy Error",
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

                // Get settings
                var settings = _dbManager.GetAppSettings();

                LogManager.Info($"API Key length: {settings.OpenAIApiKey?.Length ?? 0}");
                LogManager.Info($"API Key (first 10 chars): {(settings.OpenAIApiKey?.Length > 10 ? settings.OpenAIApiKey.Substring(0, 10) : settings.OpenAIApiKey)}");

                if (string.IsNullOrWhiteSpace(settings.OpenAIApiKey))
                {
                    LocalMessageBox.Show(
                        Strings.Main_ApiKeyRequired,
                        Strings.Main_ApiKeyRequiredTitle,
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                if (string.IsNullOrWhiteSpace(settings.SelectedModel))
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

                // Get pricing for the model (the rates are unknown if not found)
                // Without a cached price, cached tokens are charged at the input price
                var pricing = _dbManager.GetPricing(selectedCall.Model);
                double? inputRate = pricing?.InputPrice;
                double? cachedRate = pricing?.CachedInputPrice ?? pricing?.InputPrice;
                double? outputRate = pricing?.OutputPrice;

                if (pricing == null)
                {
                    LogManager.Info($"No pricing found for model '{selectedCall.Model}', so its rates are unknown");
                }

                // Create and configure window
                var loadingWindow = new ExplanationWindow("Generating explanation...\n\nThis may take a few moments.");
                loadingWindow.Owner = this;

                // Start API call when window is loaded
                loadingWindow.Loaded += async (s, args) =>
                {
                    try
                    {
                        LogManager.Info("MainWindow: Window loaded, starting API call");

                        // Call OpenAI API
                        var explainer = new OpenAIExplainer(settings.OpenAIApiKey, settings.SelectedModel);

                        var result = await explainer.ExplainTokenUsageAsync(
                            settings.ExplanationPrompt,
                            selectedCall.Model,
                            selectedCall.PromptTokens,
                            selectedCall.CachedTokens,
                            selectedCall.CompletionTokens,
                            selectedCall.TotalTokens,
                            inputRate,
                            cachedRate,
                            outputRate,
                            selectedCall.FullRequest,
                            selectedCall.FullResponse);

                        LogManager.Info("MainWindow: About to update TextBox");

                        // Update window - we're already on UI thread
                        loadingWindow.ExplanationTextBox.Text = result.Text;

                        // Set cost summary
                        if (result.TotalTokens > 0)
                        {
                            loadingWindow.CostSummaryTextBlock.Text =
                                $"Explanation used {result.TotalTokens:N0} tokens ({result.PromptTokens:N0} input + {result.CompletionTokens:N0} output) • Cost: {(result.Cost.HasValue ? $"${result.Cost:F5}" : Strings.Main_NoPrice)}";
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
                        LogManager.Info($"MainWindow API Error: {apiEx.Message}");
                        loadingWindow.ExplanationTextBox.Text = $"Error calling OpenAI API:\n\n{apiEx.Message}\n\nStack trace:\n{apiEx.StackTrace}";
                    }
                };

                // Show as modal dialog - this keeps window open
                loadingWindow.ShowDialog();

                LogManager.Info("MainWindow: ShowDialog returned");
            }
            catch (Exception ex)
            {
                LocalMessageBox.Show(
                    $"Error generating explanation:\n\n{ex.Message}",
                    "Error",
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

        private void SettingsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var settingsWindow = new SettingsWindow(_dbManager)
            {
                Owner = this
            };
            settingsWindow.ShowDialog();

            // Refresh data after settings change in case costs need recalculating
            LoadRecentCalls();
            UpdateStatistics();
        }

        private void ChangeLanguage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem && menuItem.Tag is string languageCode)
            {
                LanguageManager.SetLanguage(languageCode);
                LocalMessageBox.Show(
                    "Language changed. Please restart the application for all changes to take effect.",
                    "Language Changed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void LanguageMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var languageWindow = new LanguageWindow
            {
                Owner = this
            };
            languageWindow.ShowDialog();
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
                    Filter = "Excel files (*.xlsx)|*.xlsx|All files (*.*)|*.*",
                    FileName = $"TradosAI_Export_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx",
                    DefaultExt = ".xlsx"
                };

                if (saveDialog.ShowDialog() == true)
                {
                    // Get ALL calls from database (not just the 100 in UI)
                    var allCalls = _dbManager.GetAllCalls();

                    ExportToExcel(allCalls, saveDialog.FileName);

                    LocalMessageBox.Show(
                        $"Exported {allCalls.Count} calls to:\n{saveDialog.FileName}",
                        "Export Complete",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                LocalMessageBox.Show(
                    $"Export failed:\n\n{ex.Message}",
                    "Export Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ExportToExcel(List<ApiCallData> calls, string filePath)
        {
            using (var workbook = new XLWorkbook())
            {
                var worksheet = workbook.Worksheets.Add("API Calls");

                // Headers
                worksheet.Cell(1, 1).Value = "Reference 1";
                worksheet.Cell(1, 2).Value = "Reference 2";
                worksheet.Cell(1, 3).Value = "Timestamp";
                worksheet.Cell(1, 4).Value = "Model";
                worksheet.Cell(1, 5).Value = "Prompt Tokens";
                worksheet.Cell(1, 6).Value = "Completion Tokens";
                worksheet.Cell(1, 7).Value = "Total Tokens";
                worksheet.Cell(1, 8).Value = "Cost";
                worksheet.Cell(1, 9).Value = "Request";
                worksheet.Cell(1, 10).Value = "Response";

                // Format header row
                var headerRange = worksheet.Range(1, 1, 1, 10);
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Fill.BackgroundColor = XLColor.FromArgb(79, 129, 189);
                headerRange.Style.Font.FontColor = XLColor.White;
                headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

                // Data rows
                int row = 2;
                foreach (var call in calls)
                {
                    worksheet.Cell(row, 1).Value = call.Reference1;
                    worksheet.Cell(row, 2).Value = call.Reference2;
                    worksheet.Cell(row, 3).Value = call.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
                    worksheet.Cell(row, 4).Value = call.Model;
                    worksheet.Cell(row, 5).Value = call.PromptTokens;
                    worksheet.Cell(row, 6).Value = call.CompletionTokens;
                    worksheet.Cell(row, 7).Value = call.TotalTokens;
                    // Text is left out when Excel adds the column up
                    worksheet.Cell(row, 8).Value = call.Cost.HasValue ? call.Cost.Value : Strings.Main_NoPrice;
                    worksheet.Cell(row, 8).Style.NumberFormat.Format = "$0.0000";
                    worksheet.Cell(row, 9).Value = call.FullRequest ?? "";
                    worksheet.Cell(row, 10).Value = call.FullResponse ?? "";
                    row++;
                }

                // Auto-fit columns for basic data
                for (int col = 1; col <= 8; col++)
                {
                    worksheet.Column(col).AdjustToContents();
                }

                // Set fixed width for request/response columns
                worksheet.Column(9).Width = 50;
                worksheet.Column(10).Width = 50;

                // Enable text wrapping for request/response
                worksheet.Column(9).Style.Alignment.WrapText = true;
                worksheet.Column(10).Style.Alignment.WrapText = true;

                // Set vertical alignment to top for ALL cells (including header)
                var allCells = worksheet.Range(1, 1, row - 1, 10);
                allCells.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

                // Freeze header row
                worksheet.SheetView.FreezeRows(1);

                workbook.SaveAs(filePath);
            }
        }

        private void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            var result = LocalMessageBox.Show(
                "Are you sure? This will permanently delete all call history and statistics.",
                "Reset Confirmation",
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
                    "All data has been reset.",
                    "Reset Complete",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }
    }
}