using System;
using System.Globalization;
using System.Windows.Data;
using CoffeeLoyalty.WPF.Helpers;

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
