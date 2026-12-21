using System.Windows;
using TradosAIMonitor.Resources;

namespace TradosAIMonitor
{
    public partial class ExplanationWindow : Window
    {
        public string ExplanationText { get; set; } = Strings.Explanation_Loading;

        public ExplanationWindow()
        {
            InitializeComponent();
            DataContext = this;
        }

        public ExplanationWindow(string explanation) : this()
        {
            ExplanationText = explanation;
            ExplanationTextBox.Text = explanation;
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(ExplanationTextBox.Text))
            {
                Clipboard.SetText(ExplanationTextBox.Text);
                MessageBox.Show(
                    Strings.Explanation_Copied,
                    Strings.Explanation_CopiedTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
