using System.Windows;
using System.Windows.Controls;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Views;

public partial class CustomersView : UserControl
{
    public CustomersView()
    {
        InitializeComponent();

        Loaded += OnLoaded;
    }

    // Load customer data when the navigation section is opened.
    private async void OnLoaded(
        object sender,
        RoutedEventArgs e)
    {
        if (DataContext is CustomersViewModel viewModel)
        {
            await viewModel.LoadAsync();
        }
    }
}