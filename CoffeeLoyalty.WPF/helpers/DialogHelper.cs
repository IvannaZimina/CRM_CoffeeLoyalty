using System.Windows;
using CoffeeLoyalty.WPF.Views;

namespace CoffeeLoyalty.WPF.Helpers;

// Centralizes presentation-only modal windows and themed messages.
public static class DialogHelper
{
    // ==========================================
    // MODAL WINDOWS
    // ==========================================

    // Shows a supplied dialog and returns its original nullable DialogResult.
    // The caller is responsible for creating the dialog and its ViewModel.
    public static bool? ShowModalDialog(Window dialog, object? dataContext = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        // Preserve the dialog's existing DataContext when none is supplied.
        if (dataContext is not null)
        {
            dialog.DataContext = dataContext;
        }

        // Respect an explicitly assigned owner, and never assign a window to itself.
        var owner = GetActiveWindow() ?? GetMainWindow();
        if (dialog.Owner is null && owner is not null && !ReferenceEquals(dialog, owner))
        {
            dialog.Owner = owner;
        }

        if (dialog.Owner is null && dialog.WindowStartupLocation == WindowStartupLocation.CenterOwner)
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return dialog.ShowDialog();
    }

    // ==========================================
    // THEMED MESSAGES
    // ==========================================

    // Returns true only for an explicit Yes response. Defaults to No.
    public static bool Confirm(string message, string title) =>
        ShowMessage(message, title, MessageDialogKind.Confirmation) == true;

    public static void ShowError(string message, string title) =>
        ShowMessage(message, title, MessageDialogKind.Error);

    public static void ShowInfo(string message, string title) =>
        ShowMessage(message, title, MessageDialogKind.Information);

    public static void ShowWarning(string message, string title) =>
        ShowMessage(message, title, MessageDialogKind.Warning);

    private static bool? ShowMessage(string message, string title, MessageDialogKind kind)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(title);

        // ShowModalDialog uses the active owner first, including existing modal editors.
        return ShowModalDialog(new MessageDialogWindow(message, title, kind));
    }

    private static Window? GetMainWindow()
    {
        var window = Application.Current?.MainWindow;
        return window is { IsLoaded: true, IsVisible: true } ? window : null;
    }

    private static Window? GetActiveWindow()
    {
        var app = Application.Current;
        if (app is null)
        {
            return null;
        }

        foreach (Window window in app.Windows)
        {
            if (window.IsActive && window.IsLoaded && window.IsVisible)
            {
                return window;
            }
        }

        return null;
    }
}
