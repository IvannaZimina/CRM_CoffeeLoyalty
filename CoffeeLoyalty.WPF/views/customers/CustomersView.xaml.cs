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

    // Presentation-only sizing: the card table uses the remaining panel height,
    // while card actions stay outside the scrolling content. At very short
    // heights the outer details scroll remains available.
    private void OnCustomerDetailsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (CardsGrid is null || CustomerDetailsHost is null || CustomerProfile is null ||
            CardsTableFrame is null || CustomerCardActions is null ||
            CustomerDetailsHost.ActualHeight <= 0)
        {
            return;
        }

        const double preferredMinimum = 200;
        const double compactMinimum = 144;
        const double maximum = 340;
        var chrome = CardsTableFrame.Padding.Top + CardsTableFrame.Padding.Bottom +
                     CardsTableFrame.BorderThickness.Top + CardsTableFrame.BorderThickness.Bottom;
        var available = CustomerDetailsHost.ActualHeight - CustomerProfile.ActualHeight -
                        CustomerCardActions.ActualHeight - CustomerCardActions.Margin.Top -
                        CustomerCardActions.Margin.Bottom - chrome;
        var limit = Math.Clamp(Math.Floor(available), compactMinimum, maximum);
        CardsGrid.MinHeight = Math.Min(preferredMinimum, limit);
        CardsGrid.MaxHeight = limit;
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
