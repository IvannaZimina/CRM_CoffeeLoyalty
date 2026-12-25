using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CoffeeLoyalty.Core.resources;

namespace CoffeeLoyalty.WPF.Views;

public enum MessageDialogKind
{
    Confirmation,
    Information,
    Warning,
    Error
}

/// <summary>A presentation-only modal message. Only an explicit positive action returns true.</summary>
public partial class MessageDialogWindow : Window
{
    public MessageDialogWindow(string message, string title, MessageDialogKind kind)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(title);

        InitializeComponent();
        Title = title;
        MessageText.Text = message;

        var confirmation = kind == MessageDialogKind.Confirmation;
        if (confirmation)
        {
            SetResourceReference(BackgroundProperty, "CoffeeQuestionBackgroundBrush");
        }
        var (geometry, brush) = kind switch
        {
            MessageDialogKind.Confirmation => (
                "M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 M9,8 C9,4 15,4 15,8 C15,11 12,11 12,14 M12,17 V17.2",
                "CoffeePrimaryBrush"),
            MessageDialogKind.Information => (
                "M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 M12,7 V7.2 M12,10 V17",
                "CoffeePrimaryBrush"),
            MessageDialogKind.Warning => (
                "M12,3 L22,21 H2 Z M12,9 V14 M12,17 V17.2",
                "FocusBrush"),
            MessageDialogKind.Error => (
                "M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 M8,8 L16,16 M16,8 L8,16",
                "ErrorBrush"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        MessageIcon.Data = Geometry.Parse(geometry);
        MessageIcon.SetResourceReference(Shape.StrokeProperty, brush);

        DeclineButton.Visibility = confirmation ? Visibility.Visible : Visibility.Collapsed;
        DeclineButton.IsDefault = confirmation;
        AcceptButton.IsDefault = !confirmation;
        AcceptButton.Content = confirmation ? FindResource("DialogYesText") : CoreResources.BtnOk;

        // A destructive confirmation must never default to Yes.
        FocusManager.SetFocusedElement(this, confirmation ? DeclineButton : AcceptButton);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Decline_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
