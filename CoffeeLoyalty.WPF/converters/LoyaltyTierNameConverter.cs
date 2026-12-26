using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using CoffeeLoyalty.Core.resources;

namespace CoffeeLoyalty.WPF.Converters;

// Bindings can be incomplete while a row is recycled or the current customer changes.
public sealed class LoyaltyTierNameConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [int id, IReadOnlyDictionary<int, string> names] &&
        names.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : CoreResources.StatusUnavailable;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        new object[] { Binding.DoNothing, Binding.DoNothing };
}
