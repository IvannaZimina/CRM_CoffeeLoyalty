using System.Diagnostics;
using System.Windows;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.resources;

namespace CoffeeLoyalty.WPF;

// Initializes the EF Core database before opening the WPF window.
public partial class App : Application
{
    // ==========================================
    // APPLICATION STARTUP (Database initialization and window creation)
    // ==========================================

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            // Create the EF Core context factory and the original seed data provider.
            var contextFactory = new CoffeeLoyaltyDbContextFactory();
            var seedDataFactory = new SeedDataFactory();

            // Apply migrations and initialize seed data before opening the UI.
            var initializer = new DatabaseInitializer(contextFactory, seedDataFactory);
            initializer.Initialize();

            // Open the initial window only after successful database initialization.
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            // Keep technical diagnostics separate from the user-facing message.
            Trace.TraceError("Application startup failed: {0}", ex.GetType().Name);

            MessageBox.Show(
                CoreResources.ErrorApplicationStartupFailed,
                CoreResources.TitleStartupError,
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(1);
        }
    }
}