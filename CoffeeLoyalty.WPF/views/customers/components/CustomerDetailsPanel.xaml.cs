using System;
using System.Windows;
using System.Windows.Controls;

namespace CoffeeLoyalty.WPF.Views;

public partial class CustomerDetailsPanel : UserControl
{
    public CustomerDetailsPanel()
    {
        InitializeComponent();
    }

    // Presentation-only sizing: the card table uses the remaining panel height,
    // while card actions stay outside the scrolling content. At very short
    // heights the outer details scroll remains available.
    private void OnCustomerDetailsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (CardList is null || CardList.CardsGrid is null || CustomerDetailsHost is null || CustomerProfile is null ||
            CardList.CardsTableFrame is null || CustomerCardActions is null ||
            CustomerDetailsHost.ActualHeight <= 0)
        {
            return;
        }

        const double preferredMinimum = 200;
        const double compactMinimum = 144;
        const double maximum = 340;
        var chrome = CardList.CardsTableFrame.Padding.Top + CardList.CardsTableFrame.Padding.Bottom +
                     CardList.CardsTableFrame.BorderThickness.Top + CardList.CardsTableFrame.BorderThickness.Bottom;
        var available = CustomerDetailsHost.ActualHeight - CustomerProfile.ActualHeight -
                        CustomerCardActions.ActualHeight - CustomerCardActions.Margin.Top -
                        CustomerCardActions.Margin.Bottom - chrome;
        var limit = Math.Clamp(Math.Floor(available), compactMinimum, maximum);
        CardList.CardsGrid.MinHeight = Math.Min(preferredMinimum, limit);
        CardList.CardsGrid.MaxHeight = limit;
    }

}
