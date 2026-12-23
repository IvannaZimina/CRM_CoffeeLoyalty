using System;
using System.Windows;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Views;

public partial class PurchaseConfirmationView : Window
{
    /// <summary>
    /// Initializes a read-only confirmation dialog for
    /// an already completed purchase.
    /// </summary>
    public PurchaseConfirmationView(
        PurchaseConfirmationViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();

        DataContext = viewModel;
    }

    /// <summary>
    /// Closes the purchase confirmation dialog.
    /// Closing the dialog does not modify the completed purchase.
    /// </summary>
    private void OkButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        Close();
    }
}