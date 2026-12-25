using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Views;

/// <summary>Presentation control: pending selection is bound to the Logs ViewModel.</summary>
public partial class AuditActionFilterPicker : UserControl
{
    public static readonly DependencyProperty AllActionsOptionProperty =
        DependencyProperty.Register(nameof(AllActionsOption), typeof(LogActionFilterOption),
            typeof(AuditActionFilterPicker), new PropertyMetadata(null));

    public static readonly DependencyProperty ActionGroupsProperty =
        DependencyProperty.Register(nameof(ActionGroups), typeof(IReadOnlyList<LogActionFilterGroup>),
            typeof(AuditActionFilterPicker), new PropertyMetadata(null));

    public static readonly DependencyProperty SelectedFilterProperty =
        DependencyProperty.Register(nameof(SelectedFilter), typeof(LogActionFilterOption),
            typeof(AuditActionFilterPicker),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public AuditActionFilterPicker()
    {
        InitializeComponent();
        Unloaded += (_, _) => ClosePopup(false);
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled)
            {
                ClosePopup(false);
            }
        };
    }

    public LogActionFilterOption? AllActionsOption
    {
        get => (LogActionFilterOption?)GetValue(AllActionsOptionProperty);
        set => SetValue(AllActionsOptionProperty, value);
    }

    public IReadOnlyList<LogActionFilterGroup>? ActionGroups
    {
        get => (IReadOnlyList<LogActionFilterGroup>?)GetValue(ActionGroupsProperty);
        set => SetValue(ActionGroupsProperty, value);
    }

    public LogActionFilterOption? SelectedFilter
    {
        get => (LogActionFilterOption?)GetValue(SelectedFilterProperty);
        set => SetValue(SelectedFilterProperty, value);
    }

    private void OnFilterSelected(object sender, RoutedEventArgs e)
    {
        if (IsEnabled && sender is Button { Tag: LogActionFilterOption option })
        {
            // SetCurrentValue preserves the consumer's two-way binding.
            SetCurrentValue(SelectedFilterProperty, option);
            ClosePopup(true);
        }
    }

    private void OnPopupOpened(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (FilterPopup.IsOpen)
            {
                AllActionsButton.Focus();
            }
        }));
    }

    private void OnTogglePreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.F4 || (key == Key.Down && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
        {
            FilterToggle.SetCurrentValue(ToggleButton.IsCheckedProperty, !FilterPopup.IsOpen);
            e.Handled = true;
        }
        else if (key == Key.Escape && FilterPopup.IsOpen)
        {
            ClosePopup(true);
            e.Handled = true;
        }
    }

    private void OnPopupPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ClosePopup(true);
            e.Handled = true;
        }
    }

    private void ClosePopup(bool restoreFocus)
    {
        FilterToggle.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        FilterPopup.SetCurrentValue(Popup.IsOpenProperty, false);
        if (restoreFocus && IsEnabled)
        {
            FilterToggle.Focus();
        }
    }
}
