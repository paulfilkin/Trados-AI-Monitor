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
                CurrentPrice = change.Current == null ? Strings.Main_NoPrice : Format(change.Current);
                NewPrice = Format(change.New);
            }

            public string ModelId { get; }
            public string CurrentPrice { get; }
            public string NewPrice { get; }

            private static string Format(ModelPrice price)
            {
                var cached = price.CachedInputPrice.HasValue ? PriceText.Format(price.CachedInputPrice) : "-";
                return $"{PriceText.Format(price.InputPrice)} / {cached} / {PriceText.Format(price.OutputPrice)}";
            }
        }
    }
}
