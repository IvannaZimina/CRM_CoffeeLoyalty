using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CoffeeLoyalty.WPF.Converters;

// Display audit timestamps in the same local calendar used by the date filters.
public sealed class AuditLocalTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DateTime timestamp)
            return DependencyProperty.UnsetValue;

        // Historical timestamps without an offset are interpreted as UTC by the repository.
        if (timestamp.Kind == DateTimeKind.Unspecified)
            timestamp = DateTime.SpecifyKind(timestamp, DateTimeKind.Utc);

        return timestamp.ToLocalTime();
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}
