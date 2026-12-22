using System;
using System.Globalization;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// Shows and reads prices, which have a decimal point in every language.
    /// </summary>
    public static class PriceText
    {
        // Far above any real price
        public const double Highest = 10_000;

        public static string Format(double? price)
        {
            return price?.ToString("0.00####", CultureInfo.InvariantCulture) ?? "";
        }

        /// <summary>
        /// Reads a price. A decimal comma is accepted as well, because many languages use one.
        /// </summary>
        public static bool TryRead(string text, out double price)
        {
            return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out price)
                && price <= Highest;
        }
    }
}
