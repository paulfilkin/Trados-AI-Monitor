using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using TradosAIMonitor.Data;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;
using WinForms = System.Windows.Forms;
using System.ComponentModel;
using System.Windows.Media;

namespace TradosAIMonitor
{
    public partial class SettingsWindow : Window
    {
        private readonly DatabaseManager _dbManager;
        private ObservableCollection<ModelPricingData> _pricingData;
        private AppSettingsData _appSettings;
        private bool _isLoading = false;
        private object? _originalCellValue;

        public SettingsWindow(DatabaseManager dbManager)
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;

            // Ensure window appears on a visible screen
            Loaded += SettingsWindow_Loaded;
            Closing += SettingsWindow_Closing;

            _dbManager = dbManager;
            _pricingData = new ObservableCollection<ModelPricingData>();
            _appSettings = new AppSettingsData();
            LoadPricingData();
            LoadAppSettings();
            SetColumnHeaders();
            FetchPricesButton.ToolTip = string.Format(Strings.Settings_FetchPricesTooltip, PriceList.SourceName);
        }

        private void SetColumnHeaders()
        {
            // Set DataGrid column headers programmatically to ensure localisation works
            PricingGrid.Columns[0].Header = Strings.Settings_ApiModelIdColumn;
            PricingGrid.Columns[1].Header = Strings.Settings_DisplayNameColumn;
            PricingGrid.Columns[2].Header = Strings.Settings_InputColumn;
            PricingGrid.Columns[3].Header = Strings.Settings_CachedInputColumn;
            PricingGrid.Columns[4].Header = Strings.Settings_OutputColumn;
            PricingGrid.Columns[5].Header = Strings.Settings_LastCheckedColumn;
            PricingGrid.Columns[6].Header = Strings.Settings_SourceColumn;
        }

        private void CheckForPricingUpdates()
        {
            if (_dbManager.HasDefaultPricingUpdatesAvailable())
            {
                // Create a custom dialog with checkbox
                var messageText = string.Format(Strings.Settings_UpdatesAvailable, DatabaseManager.CurrentDefaultPricingVersion);

                var dialog = new Window
                {
                    Title = Strings.Settings_UpdatesAvailableTitle,
                    Width = 450,
                    SizeToContent = SizeToContent.Height,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = this,
                    ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false,
                    FlowDirection = LanguageManager.FlowDirection
                };

                var grid = new Grid { Margin = new Thickness(20) };
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var message = new TextBlock
                {
                    Text = messageText,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Top
                };
                Grid.SetRow(message, 0);
                grid.Children.Add(message);

                var checkBox = new CheckBox
                {
                    Content = Strings.Settings_DontAskAgain,
                    Margin = new Thickness(0, 10, 0, 15)
                };
                Grid.SetRow(checkBox, 1);
                grid.Children.Add(checkBox);

                var buttonPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                Grid.SetRow(buttonPanel, 2);

                var yesButton = new Button
                {
                    Content = Strings.Common_Yes,
                    Width = 80,
                    Margin = new Thickness(0, 0, 10, 0),
                    IsDefault = true
                };
                yesButton.Click += (s, e) => { dialog.DialogResult = true; dialog.Close(); };
                buttonPanel.Children.Add(yesButton);

                var noButton = new Button
                {
                    Content = Strings.Common_No,
                    Width = 80,
                    IsCancel = true
                };
                noButton.Click += (s, e) => { dialog.DialogResult = false; dialog.Close(); };
                buttonPanel.Children.Add(noButton);

                grid.Children.Add(buttonPanel);
                dialog.Content = grid;

                var result = dialog.ShowDialog();

                if (result == true)
                {
                    _dbManager.ApplyDefaultPricingUpdates();
                    LoadPricingData();
                    LoadAppSettings();
                }

                // If checkbox ticked OR user clicked Yes, don't ask again
                if (checkBox.IsChecked == true || result == true)
                {
                    _dbManager.SetDefaultPricingVersion(DatabaseManager.CurrentDefaultPricingVersion);
                }
            }
        }

        private void SettingsWindow_Closing(object? sender, CancelEventArgs e)
        {
            // Commit any pending edits before closing
            PricingGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            PricingGrid.CommitEdit(DataGridEditingUnit.Row, true);

            // Waits until now because the prices of a model are entered one cell at a time
            new PricingManager(_dbManager).PriceRecordedCalls();
        }

        private void LoadAppSettings()
        {
            _isLoading = true;

            _appSettings = _dbManager.GetAppSettings();

            // Set API key in PasswordBox (trim whitespace)
            ApiKeyBox.Password = _appSettings.OpenAIApiKey?.Trim() ?? "";

            // Populate model dropdown from pricing data. Explain calls OpenAI, so only its models can be used
            ModelComboBox.Items.Clear();
            foreach (var pricing in _pricingData.Where(pricing => pricing.ProviderId == Provider.OpenAI.Id))
            {
                ModelComboBox.Items.Add(pricing.ApiModelId);
            }

            // Select current model
            if (!string.IsNullOrEmpty(_appSettings.SelectedModel) &&
                ModelComboBox.Items.Contains(_appSettings.SelectedModel))
            {
                ModelComboBox.SelectedItem = _appSettings.SelectedModel;
            }
            else if (ModelComboBox.Items.Count > 0)
            {
                ModelComboBox.SelectedIndex = 0;
            }

            // Set prompt template
            PromptTemplateBox.Text = _appSettings.ExplanationPrompt ?? "";

            // Set proxy bypass list
            ProxyBypassBox.Text = _appSettings.ProxyBypassList ?? DatabaseManager.DefaultProxyBypassList;

            _isLoading = false;
        }

        private void SaveAppSettings()
        {
            if (_isLoading) return;

            _appSettings.OpenAIApiKey = ApiKeyBox.Password?.Trim() ?? "";
            _appSettings.SelectedModel = ModelComboBox.SelectedItem?.ToString() ?? "";
            _appSettings.ExplanationPrompt = PromptTemplateBox.Text;
            _appSettings.ProxyBypassList = ProxyBypassBox.Text?.Trim() ?? DatabaseManager.DefaultProxyBypassList;

            // No part of the key goes in the log: users send their logs when they ask for support
            LogManager.Info($"Saving settings. API key: {(_appSettings.OpenAIApiKey.Length == 0 ? "not entered" : "entered")}");
            _dbManager.SaveAppSettings(_appSettings);
        }

        private void ApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            SaveAppSettings();
        }

        private void ModelComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SaveAppSettings();
        }

        private void PromptTemplateBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SaveAppSettings();
        }

        private void ProxyBypassBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SaveAppSettings();
        }

        private void LoadPricingData()
        {
            _pricingData.Clear();
            var allPricing = _dbManager.GetAllPricing();

            foreach (var pricing in allPricing)
            {
                // Earlier versions saved new rows under this ID, with no way to change it
                pricing.IsNew = pricing.ApiModelId == Strings.Settings_NewModelId;
                _pricingData.Add(pricing);
            }

            // Only set ItemsSource if not already set
            if (PricingGrid.ItemsSource == null)
            {
                PricingGrid.ItemsSource = _pricingData;
            }
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = e.Uri.AbsoluteUri,
                UseShellExecute = true
            });
            e.Handled = true;
        }

        private void AddModel_Click(object sender, RoutedEventArgs e)
        {
            // Start with a model that needs a price, where there is one
            var needed = _dbManager.GetCallsWithoutPrice()
                .FirstOrDefault(call => _pricingData.All(pricing => pricing.ProviderId != call.ProviderId || pricing.ApiModelId != call.Model));
            var newId = needed?.Model ?? Strings.Settings_NewModelId;
            var newProviderId = needed?.ProviderId ?? Provider.OpenAI.Id;

            // One row at a time can wait for its ID
            var waiting = _pricingData.FirstOrDefault(pricing => pricing.ProviderId == newProviderId && pricing.ApiModelId == newId);
            if (waiting != null)
            {
                SelectModel(waiting);
                return;
            }

            var newModel = new ModelPricingData
            {
                ProviderId = newProviderId,
                ApiModelId = newId,
                ModelName = needed?.Model ?? Strings.Settings_NewModelName,
                InputPrice = 0.0,
                CachedInputPrice = null, // Zero would make cached tokens free; none charges them as input
                OutputPrice = 0.0,
                LastChecked = DateTime.Now,
                IsUserModified = true,
                IsNew = true
            };

            _pricingData.Add(newModel);
            SelectModel(newModel);
            // Don't save to database yet - will be saved when user edits the row
        }

        private void SelectModel(ModelPricingData model)
        {
            PricingGrid.SelectedItem = model;
            PricingGrid.ScrollIntoView(model);
        }

        private void DeleteModel_Click(object sender, RoutedEventArgs e)
        {
            if (PricingGrid.SelectedItem is ModelPricingData selectedModel)
            {
                var result = LocalMessageBox.Show(
                    string.Format(Strings.Settings_DeleteConfirm, selectedModel.ModelName),
                    Strings.Settings_DeleteTitle,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    _dbManager.DeletePricing(selectedModel.ProviderId, selectedModel.ApiModelId);
                    _pricingData.Remove(selectedModel);
                }
            }
            else
            {
                LocalMessageBox.Show(
                    Strings.Settings_NoSelection,
                    Strings.Settings_NoSelectionTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private async void FetchPrices_Click(object sender, RoutedEventArgs e)
        {
            FetchPricesButton.IsEnabled = false;
            try
            {
                var list = PriceList.Read(await PriceList.DownloadAsync());

                // The window may have been closed while the list was on its way
                if (!IsLoaded)
                    return;

                PricingGrid.CommitEdit(DataGridEditingUnit.Row, true);
                var changes = PriceList.Compare(_dbManager.GetAllPricing(), list);
                LogManager.Info($"Fetched prices for {list.Count} models from {PriceList.SourceName}: {changes.Count} new or different");

                if (changes.Count == 0)
                {
                    LocalMessageBox.Show(Strings.Settings_PricesUpToDate, Strings.Prices_Title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var changesWindow = new PriceChangesWindow(changes) { Owner = this };
                if (changesWindow.ShowDialog() != true)
                    return;

                _dbManager.ApplyListedPrices(changesWindow.SelectedPrices, PriceList.SourceName, DateTime.Now);
                LoadPricingData();
                LoadAppSettings(); // Refresh model dropdown
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Fetching prices failed");
                if (IsLoaded)
                {
                    LocalMessageBox.Show(
                        string.Format(Strings.Settings_FetchPricesError, ex is InvalidDataException ? Strings.Settings_PriceListUnreadable : ex.Message),
                        Strings.Common_Error,
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
            finally
            {
                FetchPricesButton.IsEnabled = true;
            }
        }

        private void ResetToDefaults_Click(object sender, RoutedEventArgs e)
        {
            var result = LocalMessageBox.Show(
                Strings.Settings_ResetConfirm,
                Strings.Settings_ResetConfirmTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                _dbManager.ResetPricingToDefaults();
                LoadPricingData();
                LoadAppSettings(); // Refresh model dropdown

                LocalMessageBox.Show(
                    Strings.Settings_ResetComplete,
                    Strings.Settings_ResetCompleteTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void PricingGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
        {
            // Capture original value before edit
            var model = e.Row.Item as ModelPricingData;
            var column = e.Column;

            if (model != null)
            {
                // The ID is what the prices are looked up by, so it can be entered only on a new row
                if (column == PricingGrid.Columns[0])
                {
                    e.Cancel = !model.IsNew;
                    return;
                }

                if (column.Header.ToString() == Strings.Settings_DisplayNameColumn)
                    _originalCellValue = model.ModelName;
                else if (column.Header.ToString() == Strings.Settings_InputColumn)
                    _originalCellValue = model.InputPrice;
                else if (column.Header.ToString() == Strings.Settings_CachedInputColumn)
                    _originalCellValue = model.CachedInputPrice;
                else if (column.Header.ToString() == Strings.Settings_OutputColumn)
                    _originalCellValue = model.OutputPrice;
                else
                    _originalCellValue = null;
            }
        }

        private void PricingGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit)
                return;

            var model = e.Row.Item as ModelPricingData;
            if (model == null)
                return;

            var column = e.Column;

            // Find the TextBox - it might be the element itself or a child
            TextBox? textBox = e.EditingElement as TextBox;
            if (textBox == null)
            {
                // Try to find TextBox in visual tree
                textBox = FindVisualChild<TextBox>(e.EditingElement);
            }

            if (textBox == null)
            {
                LogManager.Info("Could not find TextBox in editing element");
                return;
            }

            if (column == PricingGrid.Columns[0])
            {
                CommitModelId(model, textBox);
                return;
            }

            // Enter ends the edit while the text box still has the focus, so its value has not reached the model yet
            textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

            var newValue = textBox.Text.Trim();
            var columnHeader = column.Header?.ToString() ?? "";
            bool valueChanged = false;

            if (columnHeader == Strings.Settings_DisplayNameColumn)
            {
                valueChanged = newValue != (_originalCellValue as string);
            }
            else if (columnHeader == Strings.Settings_InputColumn)
            {
                if (double.TryParse(newValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var newPrice))
                {
                    var original = _originalCellValue is double d ? d : 0;
                    valueChanged = Math.Abs(newPrice - original) > 0.0001;
                }
            }
            else if (columnHeader == Strings.Settings_CachedInputColumn)
            {
                var originalCached = _originalCellValue as double?;
                if (string.IsNullOrEmpty(newValue) || newValue == "-")
                {
                    valueChanged = originalCached.HasValue;
                }
                else if (double.TryParse(newValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var newPrice))
                {
                    valueChanged = !originalCached.HasValue ||
                                   Math.Abs(newPrice - originalCached.Value) > 0.0001;
                }
            }
            else if (columnHeader == Strings.Settings_OutputColumn)
            {
                if (double.TryParse(newValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var newPrice))
                {
                    var original = _originalCellValue is double d ? d : 0;
                    valueChanged = Math.Abs(newPrice - original) > 0.0001;
                }
            }

            if (valueChanged)
            {
                model.LastChecked = DateTime.Now;
                model.IsUserModified = true;
                model.Source = null;
                SaveModel(model);
            }

            _originalCellValue = null;
        }

        private void CommitModelId(ModelPricingData model, TextBox textBox)
        {
            var oldId = model.ApiModelId;
            var newId = textBox.Text.Trim();
            var inUse = _pricingData.Any(other => other != model && other.ProviderId == model.ProviderId && other.ApiModelId == newId);

            // The grid copies the text box to the model after this, so put back anything that is not wanted
            textBox.Text = newId.Length == 0 || inUse ? oldId : newId;

            if (inUse)
            {
                // After the edit has ended: a message box in the middle of it takes the focus and ends it twice
                Dispatcher.BeginInvoke(new Action(() => LocalMessageBox.Show(
                    string.Format(Strings.Settings_ModelIdInUse, newId),
                    Strings.Common_Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning)));
            }

            if (textBox.Text == oldId)
                return;

            // The row may already be saved under the old ID
            _dbManager.DeletePricing(model.ProviderId, oldId);
            model.ApiModelId = newId;
            if (model.ModelName == Strings.Settings_NewModelName || model.ModelName == oldId)
                model.ModelName = newId;
            model.LastChecked = DateTime.Now;
            SaveModel(model);
        }

        private void SaveModel(ModelPricingData model)
        {
            // A row still waiting for its ID is saved when it gets one
            if (model.ApiModelId != Strings.Settings_NewModelId)
            {
                LogManager.Info($"Saved pricing for {model.ApiModelId}");
                _dbManager.UpsertPricing(model);
            }

            // Defer refresh until application is idle and not editing
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!PricingGrid.IsKeyboardFocusWithin ||
                    (PricingGrid.CommitEdit(DataGridEditingUnit.Row, true)))
                {
                    PricingGrid.Items.Refresh();
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void SettingsWindow_Loaded(object? sender, RoutedEventArgs e)
        {
            EnsureWindowIsVisible();
            CheckForPricingUpdates();
        }

        private void EnsureWindowIsVisible()
        {
            // Get DPI scale factor for this window
            var source = PresentationSource.FromVisual(this);
            double dpiScaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double dpiScaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            // Get the screen where the owner window is (or current screen if no owner)
            WinForms.Screen targetScreen;

            if (this.Owner != null)
            {
                var ownerCentre = new System.Drawing.Point(
                    (int)((this.Owner.Left + this.Owner.Width / 2) * dpiScaleX),
                    (int)((this.Owner.Top + this.Owner.Height / 2) * dpiScaleY));
                targetScreen = WinForms.Screen.FromPoint(ownerCentre);
            }
            else
            {
                targetScreen = WinForms.Screen.FromPoint(
                    new System.Drawing.Point((int)(this.Left * dpiScaleX), (int)(this.Top * dpiScaleY)));
            }

            var workingArea = targetScreen.WorkingArea;

            // Convert physical pixels to WPF units
            double maxWidth = (workingArea.Width / dpiScaleX) - 100;
            double maxHeight = (workingArea.Height / dpiScaleY) - 100;

            if (this.Width > maxWidth) this.Width = maxWidth;
            if (this.Height > maxHeight) this.Height = maxHeight;

            // Centre the window on the target screen (convert back to WPF units)
            this.Left = (workingArea.Left / dpiScaleX) + ((workingArea.Width / dpiScaleX) - this.Width) / 2;
            this.Top = (workingArea.Top / dpiScaleY) + ((workingArea.Height / dpiScaleY) - this.Height) / 2;
        }

        private void ResetRow_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var model = button?.DataContext as ModelPricingData;

            if (model == null)
                return;

            _dbManager.ResetModelToDefault(model.ProviderId, model.ApiModelId);
            LoadPricingData();
            LoadAppSettings();
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;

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

    }
}