using System.Windows;

namespace CoffeeLoyalty.WPF.Helpers;

// Centralizes presentation-only modal windows and standard message boxes.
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
        var owner = GetMainWindow();
        if (dialog.Owner is null && owner is not null && !ReferenceEquals(dialog, owner))
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog();
    }

    // ==========================================
    // MESSAGE BOXES
    // ==========================================

    // Returns true only for an explicit Yes response. Defaults to No.
    public static bool Confirm(string message, string title)
    {
        return ShowMessage(
            message,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    // Displays an error message.
    public static void ShowError(string message, string title)
    {
        ShowMessage(message, title, MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK);
    }

    // Displays an informational message.
    public static void ShowInfo(string message, string title)
    {
        ShowMessage(message, title, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
    }

    private static MessageBoxResult ShowMessage(
        string message,
        string title,
        MessageBoxButton buttons,
        MessageBoxImage image,
        MessageBoxResult defaultResult)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(title);

        // Use the active window for prompts when a modal window is already open.
        // Fall back to the main window, or show an unowned message if unavailable.
        var owner = GetActiveWindow() ?? GetMainWindow();

        return owner is null
            ? MessageBox.Show(message, title, buttons, image, defaultResult)
            : MessageBox.Show(owner, message, title, buttons, image, defaultResult);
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
