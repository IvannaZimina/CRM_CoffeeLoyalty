using CoffeeLoyalty.WPF.ViewModels;
using System.Windows.Controls;

namespace CoffeeLoyalty.WPF.Views;

public partial class AuditDateFilters : UserControl
{
    public AuditDateFilters()
    {
        InitializeComponent();
    }

    private void OnDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || DataContext is not LogsViewModel vm || !vm.CanLoadLogs) return;
        // Let the two-way binding publish the selected date first.
        Dispatcher.InvokeAsync(async () =>
        {
            if (IsLoaded && ReferenceEquals(DataContext, vm) && vm.CanLoadLogs)
                await vm.LoadAsync();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }
}
