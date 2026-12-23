using System.Diagnostics;
using System.Globalization;
using System.Windows;
using CoffeeLoyalty.Core.Interfaces.Data;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;
using CoffeeLoyalty.WPF.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeLoyalty.WPF;

// Application composition root: creates and owns shared application dependencies.
public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    // ==========================================
    // APPLICATION STARTUP
    // ==========================================

    protected override void OnStartup(StartupEventArgs e)
    {
        // Use English UI resources while keeping the user's regional formats.
        var uiCulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentUICulture = uiCulture;
        CultureInfo.CurrentUICulture = uiCulture;

        base.OnStartup(e);

        try
        {
            _serviceProvider = ConfigureServices();

            // Resolve business services and their dependencies before opening the UI.
            ValidateServices(_serviceProvider);

            // Preserve migrations and seed data initialization.
            _serviceProvider.GetRequiredService<DatabaseInitializer>().Initialize();

            // Keep the application alive while moving from the modal sign-in to the main shell.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var login = _serviceProvider.GetRequiredService<LoginWindow>();
            MainWindow = login;

            if (login.ShowDialog() != true ||
                !_serviceProvider.GetRequiredService<IAuthService>().IsAuthenticated)
            {
                Shutdown();
                return;
            }

            // Only a successful authenticated session can open the main application window.
            var window = _serviceProvider.GetRequiredService<MainWindow>();
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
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

    // ==========================================
    // DEPENDENCY REGISTRATION
    // ==========================================

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        // Shared factory creates short-lived contexts; no DbContext is held globally.
        services.AddSingleton<IDbContextFactory<CoffeeLoyaltyDbContext>>(
            _ => new CoffeeLoyaltyDbContextFactory());
        services.AddSingleton<SeedDataFactory>();
        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<ITransactionFactory, EfTransactionFactory>();

        // Repositories share the same database configuration.
        services.AddSingleton<ICategoryRepository, CategoryRepository>();
        services.AddSingleton<ICustomerRepository, CustomerRepository>();
        services.AddSingleton<ICardRepository, CardRepository>();
        services.AddSingleton<IDrinkRepository, DrinkRepository>();
        services.AddSingleton<IEmployeeRepository, EmployeeRepository>();
        services.AddSingleton<IPurchaseRepository, PurchaseRepository>();
        services.AddSingleton<IPurchaseItemRepository, PurchaseItemRepository>();
        services.AddSingleton<IUserDrinkRepository, UserDrinkRepository>();
        services.AddSingleton<ILogRepository, LogRepository>();

        // Register one session and expose that same instance through its read-only interface.
        services.AddSingleton<EmployeeSession>();
        services.AddSingleton<ICurrentEmployeeContext>(
            provider => provider.GetRequiredService<EmployeeSession>());

        // Application-wide business services.
        services.AddSingleton<IAuthService, AuthService>();
        services.AddSingleton<ILogService, LogService>();
        services.AddSingleton<ICustomerService, CustomerService>();
        services.AddSingleton<IDrinkService, DrinkService>();
        services.AddSingleton<IBonusService, BonusService>();
        services.AddSingleton<IPurchaseService, PurchaseService>();
        services.AddSingleton<IDataTransferService, DataTransferService>();

        // Customer management uses a fresh ViewModel and modal editor.
        services.AddTransient<ICustomerDialogService, CustomerDialogService>();
        services.AddTransient<CustomersViewModel>();

        // Each login attempt uses a new presentation instance and the same shared auth service.
        services.AddTransient<LoginViewModel>();
        services.AddTransient<LoginWindow>();

        // Main application shell and navigation.
        services.AddTransient<MainViewModel>();
        services.AddTransient<MainWindow>();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

    private static void ValidateServices(IServiceProvider provider)
    {
        // Resolve all business services, including their transitive dependencies.
        provider.GetRequiredService<IAuthService>();
        provider.GetRequiredService<ILogService>();
        provider.GetRequiredService<ICustomerService>();
        provider.GetRequiredService<IDrinkService>();
        provider.GetRequiredService<IBonusService>();
        provider.GetRequiredService<IPurchaseService>();
        provider.GetRequiredService<IDataTransferService>();
    }

    // ==========================================
    // APPLICATION SHUTDOWN
    // ==========================================

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _serviceProvider?.Dispose();
            _serviceProvider = null;
        }
        finally
        {
            base.OnExit(e);
        }
    }
}
