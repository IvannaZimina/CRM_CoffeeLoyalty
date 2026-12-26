using System;
using System.Windows;
using System.Windows.Controls;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Views;

public partial class CustomersView : UserControl
{
    private CustomersViewModel? _activeViewModel;

    public CustomersView()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _activeViewModel = DataContext as CustomersViewModel;
        _activeViewModel?.ResumeLiveSearch();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _activeViewModel?.PauseLiveSearch();
        _activeViewModel = null;
    }
}
