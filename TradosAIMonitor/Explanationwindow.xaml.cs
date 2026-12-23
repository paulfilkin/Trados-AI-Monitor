using System.Windows;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;

namespace TradosAIMonitor
{
    public partial class ExplanationWindow : Window
    {
        public string ExplanationText { get; set; } = Strings.Explanation_Loading;

        public ExplanationWindow()
        {
            InitializeComponent();
            FlowDirection = LanguageManager.FlowDirection;
            WindowPlacement.OpenOverOwner(this);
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
                LocalMessageBox.Show(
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
