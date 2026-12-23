using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CoffeeLoyalty.WPF.Views;

public partial class CartPanel : UserControl
{
    public CartPanel()
    {
        InitializeComponent();
    }

    // Refresh the displayed value after the ViewModel
    // has applied the allowed bonus redemption limits.
    private void BonusInput_LostKeyboardFocus(
        object sender,
        KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox textBox &&
            !Validation.GetHasError(textBox))
        {
            textBox
                .GetBindingExpression(TextBox.TextProperty)
                ?.UpdateTarget();
        }
    }

    // Restore the bound value when redemption
    // becomes unavailable or is switched off.
    private void BonusInput_IsEnabledChanged(
        object sender,
        DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox textBox &&
            !textBox.IsEnabled)
        {
            textBox
                .GetBindingExpression(TextBox.TextProperty)
                ?.UpdateTarget();
        }
    }
}