using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using CoffeeLoyalty.Core.DTOs;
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

// Application composition root:
// creates and owns shared application dependencies.
public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    // ==========================================
    // APPLICATION STARTUP
    // ==========================================

    protected override void OnStartup(StartupEventArgs e)
    {
        // Use English UI resources while keeping
        // the user's regional formats.
        var uiCulture = CultureInfo.GetCultureInfo("en-US");

        CultureInfo.DefaultThreadCurrentUICulture = uiCulture;
        CultureInfo.CurrentUICulture = uiCulture;

        base.OnStartup(e);

        try
        {
            _serviceProvider = ConfigureServices();

            // Resolve business services and dependencies.
            ValidateServices(_serviceProvider);

            // Initialize the database once during
            // application startup.
            _serviceProvider
                .GetRequiredService<DatabaseInitializer>()
                .Initialize();

            ShowLoginAndMainWindow();
        }
        catch (Exception exception)
        {
            HandleStartupFailure(exception);
        }
    }

    // ==========================================
    // APPLICATION WINDOW LIFECYCLE
    // ==========================================

    private void ShowLoginAndMainWindow()
    {
        try
        {
            var provider = _serviceProvider
                ?? throw new InvalidOperationException(
                    "Application services are not configured.");

            // Keep the application alive during
            // window transitions.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var login = provider
                .GetRequiredService<LoginWindow>();

            MainWindow = login;

            // Only a successful authenticated session
            // can open MainWindow.
            if (login.ShowDialog() != true ||
                !provider.GetRequiredService<IAuthService>()
                    .IsAuthenticated)
            {
                Shutdown();
                return;
            }

            // Create a new application shell
            // for the authenticated session.
            var window = provider
                .GetRequiredService<MainWindow>();

            if (window.DataContext is not MainViewModel viewModel)
            {
                throw new InvalidOperationException(
                    "MainWindow does not have a MainViewModel.");
            }

            viewModel.LogoutSucceeded += OnLogoutSucceeded;

            // Release the logout event subscription
            // when the window closes.
            window.Closed += (_, _) =>
            {
                viewModel.LogoutSucceeded -= OnLogoutSucceeded;
            };

            MainWindow = window;

            ShutdownMode = ShutdownMode.OnMainWindowClose;

            window.Show();
        }
        catch (Exception exception)
        {
            HandleStartupFailure(exception);
        }
    }

    private void OnLogoutSucceeded(object? sender, EventArgs e)
    {
        var window = MainWindow;

        if (window is null ||
            !ReferenceEquals(window.DataContext, sender))
        {
            return;
        }

        // Prevent application shutdown when
        // the old MainWindow is closed.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        window.Close();

        // Open a new login dialog after
        // the logout command has completed.
        Dispatcher.BeginInvoke(
            new Action(ShowLoginAndMainWindow));
    }

    private void HandleStartupFailure(Exception exception)
    {
        // Keep technical diagnostics separate
        // from the user-facing message.
        Trace.TraceError(
            "Application startup failed: {0}",
            exception.GetType().Name);

        MessageBox.Show(
            CoreResources.ErrorApplicationStartupFailed,
            CoreResources.TitleStartupError,
            MessageBoxButton.OK,
            MessageBoxImage.Error);

        Shutdown(1);
    }

    // ==========================================
    // POS PRESENTATION CALLBACKS
    // ==========================================

    // Display the confirmation for an already
    // committed purchase.
    private static void ShowPurchaseCompleted(
        PurchaseResult purchaseResult)
    {
        ArgumentNullException.ThrowIfNull(purchaseResult);

        // Create an independent, read-only snapshot
        // of the completed purchase.
        var viewModel = new PurchaseConfirmationViewModel(
            purchaseResult);

        var dialog = new PurchaseConfirmationView(
            viewModel);

        // Keep the confirmation modal and centered
        // over the current application shell.
        var owner = Current?.MainWindow;

        if (owner is not null && owner.IsLoaded)
        {
            dialog.Owner = owner;

            dialog.WindowStartupLocation =
                WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation =
                WindowStartupLocation.CenterScreen;
        }

        // Closing the confirmation does not change
        // the committed purchase result.
        dialog.ShowDialog();
    }

    // Display checkout errors through the
    // presentation layer.
    private static void ShowCheckoutError(string message)
    {
        ShowPosMessage(
            message,
            CoreResources.TitleError,
            MessageBoxImage.Error);
    }

    private static void ShowPosMessage(
        string message,
        string title,
        MessageBoxImage image)
    {
        var owner = Current?.MainWindow;

        if (owner is not null && owner.IsLoaded)
        {
            MessageBox.Show(
                owner,
                message,
                title,
                MessageBoxButton.OK,
                image);

            return;
        }

        MessageBox.Show(
            message,
            title,
            MessageBoxButton.OK,
            image);
    }

    // ==========================================
    // DEPENDENCY REGISTRATION
    // ==========================================

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        // Shared factory creates short-lived contexts.
        // No DbContext is held globally.
        services.AddSingleton<
            IDbContextFactory<CoffeeLoyaltyDbContext>>(
                _ => new CoffeeLoyaltyDbContextFactory());

        services.AddSingleton<SeedDataFactory>();

        services.AddSingleton<DatabaseInitializer>();

        services.AddSingleton<
            ITransactionFactory,
            EfTransactionFactory>();

        // ==========================================
        // REPOSITORIES
        // ==========================================

        services.AddSingleton<
            ICategoryRepository,
            CategoryRepository>();

        services.AddSingleton<
            ICustomerRepository,
            CustomerRepository>();

        services.AddSingleton<
            ICardRepository,
            CardRepository>();

        services.AddSingleton<
            IDrinkRepository,
            DrinkRepository>();

        services.AddSingleton<
            IEmployeeRepository,
            EmployeeRepository>();

        services.AddSingleton<
            IPurchaseRepository,
            PurchaseRepository>();

        services.AddSingleton<
            IPurchaseItemRepository,
            PurchaseItemRepository>();

        services.AddSingleton<
            IUserDrinkRepository,
            UserDrinkRepository>();

        services.AddSingleton<
            ILogRepository,
            LogRepository>();

        // ==========================================
        // EMPLOYEE SESSION
        // ==========================================

        // Register one session and expose the same
        // instance through its read-only interface.
        services.AddSingleton<EmployeeSession>();

        services.AddSingleton<ICurrentEmployeeContext>(
            provider =>
                provider.GetRequiredService<EmployeeSession>());

        // ==========================================
        // CORE BUSINESS SERVICES
        // ==========================================

        services.AddSingleton<
            IAuthService,
            AuthService>();

        services.AddSingleton<
            ILogService,
            LogService>();

        services.AddSingleton<
            ICustomerService,
            CustomerService>();

        services.AddSingleton<
            IDrinkService,
            DrinkService>();

        services.AddSingleton<
            IBonusService,
            BonusService>();

        services.AddSingleton<
            IPurchaseService,
            PurchaseService>();

        services.AddSingleton<
            IDataTransferService,
            DataTransferService>();

        // ==========================================
        // CUSTOMER MANAGEMENT
        // ==========================================

        services.AddTransient<
            ICustomerDialogService,
            CustomerDialogService>();

        services.AddTransient<CustomersViewModel>();
        // ==========================================
        // DRINK MANAGEMENT
        // ==========================================

        services.AddTransient<
            IDrinkDialogService,
            DrinkDialogService>();

        services.AddTransient<DrinksViewModel>();

        // Each authenticated shell has its own audit log state.
        services.AddTransient<LogsViewModel>();

        // Each authenticated shell has its own JSON transfer state.
        services.AddTransient<ImportExportViewModel>();

        services.AddTransient<SettingsViewModel>();

        // ==========================================
        // POS VIEWMODEL
        // ==========================================

        // Each application shell receives its own
        // POS presentation state.
        services.AddTransient<CashierViewModel>(
            provider => new CashierViewModel(

                provider
                    .GetRequiredService<ICustomerService>(),

                provider
                    .GetRequiredService<IDrinkService>(),

                provider
                    .GetRequiredService<IBonusService>(),

                provider
                    .GetRequiredService<IAuthService>(),

                provider
                    .GetRequiredService<ICurrentEmployeeContext>(),

                provider
                    .GetRequiredService<ICustomerDialogService>(),

                provider
                    .GetRequiredService<IPurchaseService>(),

                // Present the committed purchase result
                // using the dedicated confirmation dialog.
                ShowPurchaseCompleted,

                // Checkout error presentation.
                ShowCheckoutError
            ));

        // ==========================================
        // LOGIN
        // ==========================================

        // Each login attempt uses a new presentation
        // instance and the same shared auth service.
        services.AddTransient<LoginViewModel>();

        services.AddTransient<LoginWindow>();

        // ==========================================
        // MAIN APPLICATION SHELL
        // ==========================================

        // Each authenticated session receives
        // a new application shell.
        services.AddTransient<MainViewModel>();

        services.AddTransient<MainWindow>();

        return services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });
    }

    // ==========================================
    // SERVICE VALIDATION
    // ==========================================

    private static void ValidateServices(
        IServiceProvider provider)
    {
        // Resolve all business services,
        // including their transitive dependencies.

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