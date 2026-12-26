using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Views;

public partial class AuditActionFilterPicker : UserControl
{
    public AuditActionFilterPicker() => InitializeComponent();

    private async void OnFilterSelected(object sender, RoutedEventArgs e)
    {
        if (DataContext is LogsViewModel vm && sender is CheckBox { Tag: LogActionFilterOption option })
            await vm.ToggleActionAsync(option);
    }
}

public sealed class AuditCheckedStateConverter : IMultiValueConverter
{
    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length == 3 && values[0] is LogsViewModel vm && values[2] is LogActionFilterOption option)
            return vm.CheckState(option);
        return false;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
