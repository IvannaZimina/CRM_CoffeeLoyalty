using System;
using System.ComponentModel;
using System.Windows;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel
            ?? throw new ArgumentNullException(nameof(viewModel));

        InitializeComponent();

        DataContext = _viewModel;
    }

    // Prevent closing the application during
    // incompatible operations and session cleanup.
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        if (!_viewModel.CanCloseWindow)
        {
            e.Cancel = true;
        }
    }
}