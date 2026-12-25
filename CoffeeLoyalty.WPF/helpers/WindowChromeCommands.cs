using System.Windows;
using System.Windows.Input;
using CoffeeLoyalty.WPF.Commands;

namespace CoffeeLoyalty.WPF.Helpers;

/// <summary>Presentation commands shared by every CoffeeLoyalty title bar.</summary>
public static class WindowChromeCommands
{
    public static ICommand Close { get; } = new RelayCommand(
        parameter => ((Window)parameter!).Close(),
        parameter => parameter is Window);

    public static ICommand Minimize { get; } = new RelayCommand(
        parameter => ((Window)parameter!).WindowState = WindowState.Minimized,
        parameter => parameter is Window { ResizeMode: not ResizeMode.NoResize });

    public static ICommand ToggleMaximize { get; } = new RelayCommand(
        parameter =>
        {
            var window = (Window)parameter!;
            window.WindowState = window.WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        },
        parameter => parameter is Window { ResizeMode: ResizeMode.CanResize or ResizeMode.CanResizeWithGrip });
}
