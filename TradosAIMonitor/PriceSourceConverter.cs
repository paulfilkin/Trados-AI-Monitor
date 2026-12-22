using System;
using System.Globalization;
using System.Windows.Data;
using TradosAIMonitor.Data;
using TradosAIMonitor.Resources;

namespace TradosAIMonitor
{
    /// <summary>
    /// Says where the price of a model came from.
    /// </summary>
    public class PriceSourceConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not ModelPricingData pricing)
                return "";

            return pricing.IsUserModified ? Strings.Settings_SourceUser : pricing.Source ?? Strings.Settings_SourceInstalled;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
