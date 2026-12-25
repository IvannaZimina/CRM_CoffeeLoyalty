using System;
using System.Globalization;
using System.Windows.Data;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Converters;

public sealed class AuditActionDisplayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        AuditLogPresentation.ForAction(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class AuditObjectDisplayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        AuditLogPresentation.ForObjectType(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

// The popup option highlight follows the one bound selection, including whole categories.
public sealed class AuditFilterSelectionConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 &&
        values[0] is LogActionFilterOption option &&
        values[1] is LogActionFilterOption selected &&
        option == selected;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        new object[] { Binding.DoNothing, Binding.DoNothing };
}
