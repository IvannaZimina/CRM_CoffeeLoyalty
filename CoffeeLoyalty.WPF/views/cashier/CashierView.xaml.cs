using System.Windows;
using System.Windows.Controls;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Views;

public partial class CashierView : UserControl
{
    public CashierView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    // Forward the view lifecycle without loading data in code-behind.
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is CashierViewModel viewModel)
            await viewModel.EnsureLoadedAsync();
    }
}