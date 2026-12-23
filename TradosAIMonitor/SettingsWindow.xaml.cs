using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using TradosAIMonitor.Data;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;
using TradosAIMonitor.Updates;
using WinForms = System.Windows.Forms;
using System.ComponentModel;

namespace TradosAIMonitor
{
    public partial class SettingsWindow : Window
    {
        private readonly DatabaseManager _dbManager;
        private PriceBook _prices;
        private PriceRow? _shownRow;
        private bool _isPriceEdited = false;
        private AppSettingsData _appSettings;
        private bool _isLoading = false;

        public SettingsWindow(DatabaseManager dbManager)
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;

            // Ensure window appears on a visible screen
            Loaded += SettingsWindow_Loaded;
            Closing += SettingsWindow_Closing;

            _dbManager = dbManager;
            _prices = _dbManager.GetPrices();
            _appSettings = new AppSettingsData();
            LoadProviders();
            ShowRows();
            LoadAppSettings();
            FetchPricesButton.ToolTip = string.Format(Strings.Settings_FetchPricesTooltip, PriceList.SourceName);
        }

        /// <summary>
        /// A model in the table, as it is shown.
        /// </summary>
        private sealed record ShownRow(PriceRow Row)
        {
            public string Model => Row.ApiModelId;
            public string Provider => Row.ProviderName;
            public string Calls => Row.Calls.ToString("N0");
            public string Input => Show(Row.Price?.InputPrice);
            public string Cached => Show(Row.Price?.CachedInputPrice);
            public string Output => Show(Row.Price?.OutputPrice);

            public string Source => Row.Price == null ? Strings.Main_NoPrice
                : Row.Price.IsOwn ? Strings.Settings_SourceUser
                : Row.Price.Source ?? Strings.Settings_SourceInstalled;
        }

        /// <summary>
        /// Rates of the selected model, as they are shown.
        /// </summary>
        private sealed record ShownRates(TierRates Rates)
        {
            public string Name => TierText.Name(Rates.Tier, Rates.AbovePromptTokens);
            public string Input => Show(Rates.Rates.InputPrice);
            public string Cached => Show(Rates.Rates.CachedInputPrice);
            public string CacheWrite => Show(Rates.Rates.CacheWritePrice);
            public string Output => Show(Rates.Rates.OutputPrice);
        }

        private static string Show(double? price) => price.HasValue ? PriceText.Format(price) : "-";

        private sealed record ProviderChoice(string? Id, string Name);

        private void LoadProviders()
        {
            ProviderBox.Items.Add(new ProviderChoice(null, Strings.Prices_AllProviders));
            foreach (var provider in Provider.All)
                ProviderBox.Items.Add(new ProviderChoice(provider.Id, provider.Name));

            ProviderBox.SelectedIndex = 0;
            ProviderBox.Visibility = Provider.All.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        // Null when all providers are shown
        private string? SelectedProviderId => (ProviderBox.SelectedItem as ProviderChoice)?.Id;

        private void SettingsWindow_Closing(object? sender, CancelEventArgs e)
        {
            // A price that was typed but not saved
            e.Cancel = !FinishEditing();
        }

        private void LoadAppSettings()
        {
            _isLoading = true;

            _appSettings = _dbManager.GetAppSettings();

            ExplainProviderBox.ItemsSource = Provider.All;
            ExplainProviderBox.SelectedItem = Provider.WithId(_appSettings.ExplainProviderId);
            ShowExplainAccount();

            // Set prompt template
            PromptTemplateBox.Text = _appSettings.ExplanationPrompt ?? "";

            // Set proxy bypass list
            ProxyBypassBox.Text = _appSettings.ProxyBypassList ?? DatabaseManager.DefaultProxyBypassList;

            CheckForUpdatesBox.IsChecked = _appSettings.CheckForUpdates;

            _isLoading = false;
        }

        /// <summary>
        /// Shows the key and the model of the provider that explains.
        /// </summary>
        private void ShowExplainAccount()
        {
            var provider = Provider.WithId(_appSettings.ExplainProviderId);
            var account = _appSettings.ExplainAccount;

            // Set API key in PasswordBox (trim whitespace)
            ApiKeyBox.Password = account.ApiKey.Trim();

            // Populate model dropdown from the prices of the provider. The user's model stays in it without a price
            var current = account.Model.Length > 0 ? account.Model : provider.ExplainModel;
            ModelComboBox.ItemsSource = _prices.Own.Concat(_prices.Listed)
                .Where(price => price.ProviderId == provider.Id)
                .Select(price => price.ApiModelId)
                .Append(current)
                .Distinct()
                .OrderBy(model => model, StringComparer.Ordinal)
                .ToList();
            ModelComboBox.SelectedItem = current;
        }

        private void SaveAppSettings()
        {
            if (_isLoading) return;

            _appSettings.ExplainAccount = new ExplainAccount(ApiKeyBox.Password?.Trim() ?? "", ModelComboBox.SelectedItem?.ToString() ?? "");
            _appSettings.ExplanationPrompt = PromptTemplateBox.Text;
            _appSettings.ProxyBypassList = ProxyBypassBox.Text?.Trim() ?? DatabaseManager.DefaultProxyBypassList;
            _appSettings.CheckForUpdates = CheckForUpdatesBox.IsChecked == true;

            // No part of the key goes in the log: users send their logs when they ask for support
            LogManager.Info($"Saving settings. API key: {(_appSettings.ExplainAccount.ApiKey.Length == 0 ? "not entered" : "entered")}");
            _dbManager.SaveAppSettings(_appSettings);
        }

        private void ExplainProviderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;

            // The key and the model on the page still belong to the provider chosen before, and are saved already
            _isLoading = true;
            _appSettings.ExplainProviderId = ((Provider)ExplainProviderBox.SelectedItem).Id;
            ShowExplainAccount();
            _isLoading = false;

            SaveAppSettings();
        }

        private void RestorePrompt_Click(object sender, RoutedEventArgs e)
        {
            var answer = LocalMessageBox.Show(
                Strings.Settings_RestorePromptConfirm,
                Strings.Settings_RestorePrompt,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer == MessageBoxResult.Yes)
                PromptTemplateBox.Text = ExplainPrompt.Default;
        }

        /// <summary>
        /// A newer version that Check now found.
        /// </summary>
        public UpdateRelease? NewerRelease { get; private set; }

        /// <summary>
        /// Its installer, when the user chose to install it. The main window closes the application and starts it.
        /// </summary>
        public string? InstallerPath { get; private set; }

        private void CheckForUpdatesBox_Click(object sender, RoutedEventArgs e)
        {
            SaveAppSettings();
        }

        private async void CheckNowButton_Click(object sender, RoutedEventArgs e)
        {
            CheckNowButton.IsEnabled = false;
            UpdateResultText.Text = Strings.Update_Checking;
            try
            {
                var release = await UpdateClient.Default.FindNewerAsync();
                UpdateResultText.Text = release == null
                    ? string.Format(Strings.Update_UpToDate, UpdateClient.Default.Current)
                    : string.Format(Strings.Update_Heading, release.Version);

                // The user can close the window during the check
                if (release == null || !IsVisible)
                    return;

                NewerRelease = release;
                InstallerPath = UpdateWindow.Offer(this, release);
                if (InstallerPath != null)
                {
                    Close();
                    // A price that is not saved can keep it open
                    if (IsVisible)
                        InstallerPath = null;
                }
            }
            catch (UpdateException ex)
            {
                LogManager.Warn($"The check for updates failed: {ex.Problem}, {ex.Message}");
                UpdateResultText.Text = UpdateText.Of(ex);
            }
            finally
            {
                CheckNowButton.IsEnabled = true;
            }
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

        /// <summary>
        /// Lists the models in use, or those that match the search, and keeps the selection.
        /// </summary>
        private void ShowRows()
        {
            var text = SearchBox.Text.Trim();
            var called = _dbManager.GetCalledModels();
            var rows = (text.Length == 0 ? PriceRows.Used(_prices, called) : PriceRows.Search(_prices, called, text))
                .Where(row => SelectedProviderId == null || row.ProviderId == SelectedProviderId)
                .ToList();

            var shown = rows.Select(row => new ShownRow(row)).ToList();
            PricingGrid.ItemsSource = shown;
            PricingGrid.SelectedItem = shown.FirstOrDefault(row => IsSameModel(row.Row, _shownRow));

            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ListText.Text = text.Length > 0 ? string.Format(Strings.Prices_Found, rows.Count)
                : rows.Count > 0 ? Strings.Prices_Used
                : Strings.Prices_NoneUsed;

            // A model that is not in the list can still be given a price
            var isUnknown = text.Length > 0 && !text.Any(char.IsWhiteSpace)
                && rows.All(row => !string.Equals(row.ApiModelId, text, StringComparison.OrdinalIgnoreCase));
            EnterPriceButton.Content = new TextBlock { Text = string.Format(Strings.Prices_EnterFor, text) };
            EnterPriceButton.Visibility = isUnknown ? Visibility.Visible : Visibility.Collapsed;
        }

        private static bool IsSameModel(PriceRow row, PriceRow? other)
        {
            return row.ProviderId == other?.ProviderId && row.ApiModelId == other.ApiModelId;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ShowRows();
        }

        private void ProviderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded)
                ShowRows();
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

        private void EnterPrice_Click(object sender, RoutedEventArgs e)
        {
            if (!FinishEditing())
                return;

            PricingGrid.SelectedItem = null;
            var model = SearchBox.Text.Trim();
            ShowDetails(new PriceRow(SelectedProviderId ?? Provider.ForModelName(model).Id, model, 0, null));
            InputBox.Focus();
        }

        private void PricingGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Typing in the search box can take the selected model out of the table. Its details stay
            if (PricingGrid.SelectedItem is not ShownRow { Row: var row } || IsSameModel(row, _shownRow))
                return;

            if (FinishEditing())
            {
                // Saving a price lists the rows again, so the row may be a new one
                ShowDetails(new PriceRow(row.ProviderId, row.ApiModelId, row.Calls, _prices.Find(row.ProviderId, row.ApiModelId)));
            }

            // Select the model whose details are shown: the new one, or the earlier one if its typed price could not be saved
            Dispatcher.BeginInvoke(new Action(() =>
                PricingGrid.SelectedItem = PricingGrid.Items.OfType<ShownRow>().FirstOrDefault(shown => IsSameModel(shown.Row, _shownRow))));
        }

        /// <summary>
        /// The Tab key leaves the table. The arrow keys move between its rows.
        /// </summary>
        private void PricingGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Tab || Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                return;

            Control next = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                ? (EnterPriceButton.IsVisible ? EnterPriceButton : FetchPricesButton)
                : (DetailsPanel.IsVisible ? InputBox : CloseButton);
            e.Handled = next.Focus();
        }

        /// <summary>
        /// Keeps room for the search box and a few models above the details, which scroll when they are longer.
        /// </summary>
        private void PricesPage_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            DetailsPanel.MaxHeight = Math.Max(160, e.NewSize.Height - 240);
        }

        /// <summary>
        /// The table shows all of its rows, so the wheel scrolls the details around it.
        /// </summary>
        private void ExtraRatesGrid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            ExtraRatesPanel.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
        }

        private void ExtraRatesGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Tab || Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                return;

            Control next = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? OutputBox : CloseButton;
            e.Handled = next.Focus();
        }

        private void ShowDetails(PriceRow row)
        {
            _shownRow = row;
            var price = row.Price;

            DetailsModel.Text = row.ApiModelId;
            DetailsSource.Text = price == null ? Strings.Prices_NoPriceYet
                : price.IsOwn ? string.Format(Strings.Prices_FromOwn, DateText(price))
                : price.Source == null ? string.Format(Strings.Prices_FromInstalled, DateText(price))
                : string.Format(Strings.Prices_FromList, price.Source, DateText(price));
            PricingLink.NavigateUri = Provider.All.FirstOrDefault(provider => provider.Id == row.ProviderId) is { } known ? new Uri(known.PricingPage) : null;

            InputBox.Text = PriceText.Format(price?.InputPrice);
            CachedBox.Text = PriceText.Format(price?.CachedInputPrice);
            OutputBox.Text = PriceText.Format(price?.OutputPrice);
            _isPriceEdited = false;

            // The cache write price of the standard rates is one of the extra ones
            var hasExtraRates = price != null && (price.ExtraRates.Count > 0 || price.CacheWritePrice.HasValue);
            ExtraRatesGrid.ItemsSource = hasExtraRates ? price!.AllRates.Select(rates => new ShownRates(rates)).ToList() : null;
            ExtraRatesPanel.Visibility = hasExtraRates ? Visibility.Visible : Visibility.Collapsed;

            RemovePriceButton.Visibility = _prices.FindOwn(row.ProviderId, row.ApiModelId) != null ? Visibility.Visible : Visibility.Collapsed;
            PriceError.Visibility = Visibility.Collapsed;
            DetailsPanel.Visibility = Visibility.Visible;
        }

        private static string DateText(ModelPrice price)
        {
            return price.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private void PriceBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _isPriceEdited = true;
        }

        private void PriceBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;

            SaveOwnPrice();
            e.Handled = true;
        }

        private void UseOwnPrice_Click(object sender, RoutedEventArgs e)
        {
            SaveOwnPrice();
        }

        /// <summary>
        /// Saves the typed price as the user's own. Returns false, and says why, if it is not a price.
        /// </summary>
        private bool SaveOwnPrice()
        {
            double cached = 0;
            var hasCached = CachedBox.Text.Trim().Length > 0;
            if (_shownRow == null
                || !PriceText.TryRead(InputBox.Text, out var input)
                || !PriceText.TryRead(OutputBox.Text, out var output)
                || (hasCached && !PriceText.TryRead(CachedBox.Text, out cached)))
            {
                PriceError.Visibility = Visibility.Visible;
                return false;
            }

            _dbManager.SaveOwnPrice(new ModelPrice(
                _shownRow.ProviderId, _shownRow.ApiModelId, input, hasCached ? cached : null, output, null, DateTime.Today, true));
            LogManager.Info($"Saved the user's price for {_shownRow.ApiModelId}");
            PricesChanged();
            return true;
        }

        private void RemoveOwnPrice_Click(object sender, RoutedEventArgs e)
        {
            if (_shownRow == null)
                return;

            _dbManager.DeleteOwnPrice(_shownRow.ProviderId, _shownRow.ApiModelId);
            LogManager.Info($"Removed the user's price for {_shownRow.ApiModelId}");
            PricesChanged();
        }

        /// <summary>
        /// Asks whether to save a price that was typed but not saved. Returns false if it could not be saved.
        /// </summary>
        private bool FinishEditing()
        {
            if (!_isPriceEdited || _shownRow == null)
                return true;

            var answer = LocalMessageBox.Show(
                string.Format(Strings.Prices_SaveQuestion, _shownRow.ApiModelId),
                Title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer == MessageBoxResult.Yes)
                return SaveOwnPrice();

            _isPriceEdited = false;
            return true;
        }

        private void PricesChanged()
        {
            _prices = _dbManager.GetPrices();

            // A recorded call that had no price gets its cost now
            new PricingManager(_dbManager).PriceRecordedCalls();

            if (_shownRow != null)
                ShowDetails(_shownRow with { Price = _prices.Find(_shownRow.ProviderId, _shownRow.ApiModelId) });

            ShowRows();
            LoadAppSettings(); // Refresh model dropdown
        }

        private async void FetchPrices_Click(object sender, RoutedEventArgs e)
        {
            FetchPricesButton.IsEnabled = false;
            try
            {
                var list = PriceList.Read(await PriceList.DownloadAsync(), DateTime.Today);

                // The window may have been closed while the list was on its way
                if (!IsLoaded || !FinishEditing())
                    return;

                var changes = PriceList.Compare(_prices, list, _dbManager.GetCalledModels());
                LogManager.Info($"Fetched prices for {list.Count} models from {PriceList.SourceName}: {changes.Count} of the models in use change");

                if (changes.Count > 0 && new PriceChangesWindow(changes) { Owner = this }.ShowDialog() != true)
                    return;

                _dbManager.UpdatePriceList(list);
                PricesChanged();

                if (changes.Count == 0)
                    LocalMessageBox.Show(Strings.Settings_PricesUpToDate, Strings.Prices_Title, MessageBoxButton.OK, MessageBoxImage.Information);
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

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void SettingsWindow_Loaded(object? sender, RoutedEventArgs e)
        {
            EnsureWindowIsVisible();
            SearchBox.Focus();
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
    }
}