using System;
using System.Collections.Generic;
using System.Globalization;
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

        private static Dictionary<string, ModelPricingData>? _defaultsLookup;

        public static Dictionary<string, ModelPricingData> DefaultsLookup
        {
            get
            {
                if (_defaultsLookup == null)
                {
                    _defaultsLookup = new Dictionary<string, ModelPricingData>();
                    foreach (var model in GetDefaultPricingModels())
                    {
                        _defaultsLookup[model.ApiModelId] = model;
                    }
                }
                return _defaultsLookup;
            }
        }

        private static List<ModelPricingData> GetDefaultPricingModels()
        {
            return new List<ModelPricingData>
            {
                // GPT-4o series
                new() { ApiModelId = "gpt-4o", ModelName = "GPT-4o", InputPrice = 2.50, CachedInputPrice = 1.25, OutputPrice = 10.00 },
                new() { ApiModelId = "gpt-4o-mini", ModelName = "GPT-4o mini", InputPrice = 0.15, CachedInputPrice = 0.075, OutputPrice = 0.60 },
                
                // GPT-4.1 series
                new() { ApiModelId = "gpt-4.1", ModelName = "GPT-4.1", InputPrice = 2.00, CachedInputPrice = 0.50, OutputPrice = 8.00 },
                new() { ApiModelId = "gpt-4.1-mini", ModelName = "GPT-4.1 mini", InputPrice = 0.40, CachedInputPrice = 0.10, OutputPrice = 1.60 },
                new() { ApiModelId = "gpt-4.1-nano", ModelName = "GPT-4.1 nano", InputPrice = 0.10, CachedInputPrice = 0.025, OutputPrice = 0.40 },
                
                // GPT-5 series
                new() { ApiModelId = "gpt-5", ModelName = "GPT-5", InputPrice = 1.25, CachedInputPrice = 0.125, OutputPrice = 10.00 },
                new() { ApiModelId = "gpt-5-mini", ModelName = "GPT-5 mini", InputPrice = 0.25, CachedInputPrice = 0.025, OutputPrice = 2.00 },
                new() { ApiModelId = "gpt-5-nano", ModelName = "GPT-5 nano", InputPrice = 0.05, CachedInputPrice = 0.005, OutputPrice = 0.40 },
                
                // o1 series (reasoning)
                new() { ApiModelId = "o1-mini", ModelName = "o1-mini", InputPrice = 1.10, CachedInputPrice = 0.55, OutputPrice = 4.40 },
                
                // o3 series (reasoning)
                new() { ApiModelId = "o3", ModelName = "o3", InputPrice = 2.00, CachedInputPrice = 0.50, OutputPrice = 8.00 },
                new() { ApiModelId = "o3-mini", ModelName = "o3-mini", InputPrice = 1.10, CachedInputPrice = 0.55, OutputPrice = 4.40 },
                
                // o4 series (reasoning)
                new() { ApiModelId = "o4-mini", ModelName = "o4-mini", InputPrice = 1.10, CachedInputPrice = 0.275, OutputPrice = 4.40 },
                
            };
        }

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 2 || parameter == null)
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