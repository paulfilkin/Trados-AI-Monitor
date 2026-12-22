using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;

namespace TradosAIMonitor
{
    /// <summary>
    /// Shows the prices that would change, and lets the user choose. Nothing is saved here.
    /// </summary>
    public partial class PriceChangesWindow : Window
    {
        private readonly List<PriceChange> _changes;

        public PriceChangesWindow(List<PriceChange> changes)
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;

            _changes = changes;
            IntroText.Text = string.Format(Strings.Prices_Intro, PriceList.SourceName);
            ChangesGrid.ItemsSource = changes.Select(change => new Row(change)).ToList();
        }

        public IEnumerable<ListedPrice> SelectedPrices => _changes.Where(change => change.IsSelected).Select(change => change.Listed);

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            ChangesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            DialogResult = true;
        }

        private sealed class Row
        {
            private readonly PriceChange _change;

            public Row(PriceChange change)
            {
                _change = change;
            }

            public bool IsSelected
            {
                get => _change.IsSelected;
                set => _change.IsSelected = value;
            }

            public string ModelId => _change.Listed.ApiModelId;

            public string CurrentPrice => _change.Current is { } current
                ? Format(current.InputPrice, current.CachedInputPrice, current.OutputPrice)
                : "-";

            public string NewPrice => Format(_change.Listed.InputPrice, _change.Listed.CachedInputPrice, _change.Listed.OutputPrice);

            public string Note => _change.Current == null ? Strings.Prices_NoteNew
                : _change.Current.IsUserModified ? Strings.Prices_NoteEdited
                : "";

            private static string Format(double input, double? cached, double output)
            {
                return $"{Format(input)} / {(cached.HasValue ? Format(cached.Value) : "-")} / {Format(output)}";
            }

            private static string Format(double price)
            {
                return price.ToString("0.00##", CultureInfo.InvariantCulture);
            }
        }
    }
}
