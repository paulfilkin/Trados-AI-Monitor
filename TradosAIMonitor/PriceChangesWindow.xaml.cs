using System.Collections.Generic;
using System.Linq;
using System.Windows;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;

namespace TradosAIMonitor
{
    /// <summary>
    /// Shows the prices that would change for the models in use, to accept or cancel. Nothing is saved here.
    /// </summary>
    public partial class PriceChangesWindow : Window
    {
        public PriceChangesWindow(List<PriceChange> changes)
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;
            WindowPlacement.OpenOverOwner(this);

            IntroText.Text = string.Format(Strings.Prices_Intro, PriceList.SourceName);
            ChangesGrid.ItemsSource = changes.Select(change => new Row(change)).ToList();
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        private sealed class Row
        {
            public Row(PriceChange change)
            {
                ModelId = change.ApiModelId;
                RateName = TierText.Name(change.Tier, change.AbovePromptTokens);
                CurrentPrice = Format(change.Current);
                NewPrice = Format(change.New);
            }

            public string RateName { get; }
            public string ModelId { get; }
            public string CurrentPrice { get; }
            public string NewPrice { get; }

            private static string Format(TokenRates? rates)
            {
                return rates == null
                    ? Strings.Main_NoPrice
                    : string.Join(" / ", new[] { rates.InputPrice, rates.CachedInputPrice, rates.CacheWritePrice, rates.OutputPrice }.Select(price => price.HasValue ? PriceText.Format(price) : "-"));
            }
        }
    }
}
