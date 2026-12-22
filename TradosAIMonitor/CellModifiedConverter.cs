using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using TradosAIMonitor.Data;

namespace TradosAIMonitor
{
    public class CellModifiedConverter : IMultiValueConverter
    {
        private static readonly Brush ModifiedBorderBrush = new SolidColorBrush(Color.FromRgb(220, 53, 69)); // #DC3545 red
        private static readonly Brush NormalBorderBrush = Brushes.Transparent;

        private static readonly Dictionary<string, DefaultModelPricing> DefaultsLookup =
            DefaultPricing.Models.ToDictionary(model => model.ApiModelId);

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 3 || parameter == null)
                return GetDefaultValue(targetType);

            // A fetched price can differ from the installed one without the user having edited it
            if (values[2] is not true)
                return GetDefaultValue(targetType);

            var currentValue = values[0];
            var apiModelId = values[1] as string;
            var fieldName = parameter as string;

            if (string.IsNullOrEmpty(apiModelId) || string.IsNullOrEmpty(fieldName))
                return GetDefaultValue(targetType);

            if (!DefaultsLookup.TryGetValue(apiModelId, out var defaultModel))
                return GetDefaultValue(targetType);

            bool isModified = false;

            switch (fieldName)
            {
                case "ModelName":
                    isModified = currentValue as string != defaultModel.ModelName;
                    break;
                case "InputPrice":
                    if (currentValue is double inputPrice)
                        isModified = Math.Abs(inputPrice - defaultModel.InputPrice) > 0.0001;
                    break;
                case "CachedInputPrice":
                    if (currentValue == null || currentValue == DependencyProperty.UnsetValue)
                        isModified = defaultModel.CachedInputPrice.HasValue;
                    else if (currentValue is double cachedPrice)
                        isModified = !defaultModel.CachedInputPrice.HasValue ||
                                     Math.Abs(cachedPrice - defaultModel.CachedInputPrice.Value) > 0.0001;
                    break;
                case "OutputPrice":
                    if (currentValue is double outputPrice)
                        isModified = Math.Abs(outputPrice - defaultModel.OutputPrice) > 0.0001;
                    break;
            }

            // Return appropriate type based on targetType
            if (targetType == typeof(Brush))
                return isModified ? ModifiedBorderBrush : NormalBorderBrush;

            if (targetType == typeof(Visibility))
                return isModified ? Visibility.Visible : Visibility.Collapsed;

            if (targetType == typeof(bool))
                return isModified;

            // Fallback
            return GetDefaultValue(targetType);
        }

        private object GetDefaultValue(Type targetType)
        {
            if (targetType == typeof(Brush))
                return NormalBorderBrush;
            if (targetType == typeof(Visibility))
                return Visibility.Collapsed;
            if (targetType == typeof(bool))
                return false;
            return DependencyProperty.UnsetValue;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}