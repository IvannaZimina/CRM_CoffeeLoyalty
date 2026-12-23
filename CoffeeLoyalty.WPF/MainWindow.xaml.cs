using System;
using System.Windows;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();

        DataContext = viewModel;
    }
}