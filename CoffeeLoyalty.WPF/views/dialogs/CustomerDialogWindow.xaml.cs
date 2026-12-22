using System;
using System.Windows;
using System.Windows.Controls;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Views;

public partial class CustomerDialogWindow : Window
{
    private readonly CustomerDialogViewModel _viewModel;

    public CustomerDialogWindow(CustomerDialogViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = _viewModel;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.TryAccept())
            DialogResult = true;
    }

    private void BirthCalendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
    {
        // Close only the calendar popup after a date was selected.
        if (e.AddedItems.Count > 0 && CalendarToggle.IsChecked == true &&
            (BirthCalendar.IsKeyboardFocusWithin || BirthCalendar.IsMouseOver))
            CalendarToggle.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, false);
    }
}
