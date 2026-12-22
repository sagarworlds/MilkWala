using System;
using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MilkWala.Helpers;
using MilkWala.Localization;
using MilkWala.Models;

namespace MilkWala.Converters
{
    public class StatusToColorConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is DeliveryStatus status)
            {
                return status switch
                {
                    DeliveryStatus.Delivered => Color.FromArgb("#10B981"), // Emerald Green
                    DeliveryStatus.Skipped => Color.FromArgb("#F59E0B"),   // Amber
                    DeliveryStatus.Holiday => Color.FromArgb("#6B7280"),   // Cool Gray
                    DeliveryStatus.Extra => Color.FromArgb("#8B5CF6"),     // Purple
                    DeliveryStatus.Missed => Color.FromArgb("#EF4444"),    // Red
                    DeliveryStatus.Pending => Color.FromArgb("#3B82F6"),   // Blue
                    _ => Color.FromArgb("#6B7280")
                };
            }
            return Color.FromArgb("#6B7280");
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class ComplaintStatusToColorConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is ComplaintStatus status
                ? status switch
                {
                    ComplaintStatus.Open => Color.FromArgb("#EF4444"),       // needs attention
                    ComplaintStatus.InProgress => Color.FromArgb("#F59E0B"), // being handled
                    ComplaintStatus.Closed => Color.FromArgb("#10B981"),     // resolved
                    _ => Color.FromArgb("#6B7280")
                }
                : Color.FromArgb("#6B7280");
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>Shows an enum value (delivery status, milk type, ...) in the current language.</summary>
    public class EnumTextConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is Enum e ? EnumText.For(e) : value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class TransactionTypeToColorConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return (value as string) switch
            {
                "Credit" => Color.FromArgb("#10B981"),
                "Debit" => Color.FromArgb("#EF4444"),
                _ => Color.FromArgb("#6B7280")
            };
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class DeliveryStatusToGlyphConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is DeliveryStatus status
                ? status switch
                {
                    DeliveryStatus.Delivered or DeliveryStatus.Extra => "✓",
                    DeliveryStatus.Skipped => "✕",
                    DeliveryStatus.Holiday => "⏸",
                    DeliveryStatus.Missed => "!",
                    DeliveryStatus.Pending => "•",
                    _ => "?"
                }
                : "?";
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>Translates known stored <see cref="MilkWala.Models.StoreOrder.Status"/> labels into the current language.</summary>
    public class StoreOrderStatusConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is string status && status is "Scheduled with tomorrow's milk" or "Scheduled for Delivery")
                return Strings.StoreScheduledTomorrow;

            return value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class CurrencyFormatConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is decimal amount)
            {
                return amount < 0 ? $"-₹{Math.Abs(amount):N2}" : $"₹{amount:N2}";
            }
            if (value is double dblAmount && double.IsFinite(dblAmount))
            {
                return dblAmount < 0 ? $"-₹{Math.Abs(dblAmount):N2}" : $"₹{dblAmount:N2}";
            }
            return "₹0.00";
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class InverseBoolConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is bool b)
                return !b;
            return false;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is bool b)
                return !b;
            return false;
        }
    }

    public class StringHasTextConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return !string.IsNullOrWhiteSpace(value as string);
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>
    /// Maps a bool to text. ConverterParameter is "TextWhenTrue|TextWhenFalse", e.g. "Active|Inactive".
    /// </summary>
    public class BoolToTextConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return BoolSwitch.Pick(value is true, parameter as string, fallback: value is true ? "True" : "False");
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>
    /// Maps a bool to a colour. ConverterParameter is "ColorWhenTrue|ColorWhenFalse" as hex, e.g. "#10B981|#EF4444".
    /// Falls back to cool gray when the parameter is missing, so a mistake is visible but never crashes the page.
    /// </summary>
    /// <summary>True when a <see cref="DateTime"/> is strictly after today (local date).</summary>
    public class FutureDateToBoolConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is DateTime date && date.Date > DateTime.Today;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>False for <see cref="DeliveryStatus.Holiday"/> rows so vacation-hold days cannot be marked delivered/skipped.</summary>
    public class IsNotHolidayConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is DeliveryStatus status && status != DeliveryStatus.Holiday;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>Green for zero/positive monetary amounts, red for negative losses.</summary>
    public class AmountToColorConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value switch
            {
                decimal d => d >= 0 ? Color.FromArgb("#10B981") : Color.FromArgb("#EF4444"),
                double d when double.IsFinite(d) => d >= 0 ? Color.FromArgb("#10B981") : Color.FromArgb("#EF4444"),
                _ => Color.FromArgb("#6B7280")
            };
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class BoolToColorConverter : IValueConverter
    {
        private const string FallbackColor = "#6B7280";

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return Color.FromArgb(BoolSwitch.Pick(value is true, parameter as string, FallbackColor));
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
