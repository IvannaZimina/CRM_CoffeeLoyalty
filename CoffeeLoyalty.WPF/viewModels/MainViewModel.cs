using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Commands;

namespace CoffeeLoyalty.WPF.ViewModels;

// Defines all application navigation sections.

public enum NavigationSection
{
    Pos,
    Customers,
    Drinks,
    Logs,
    ImportExport,
    Settings
}

// Coordinates the main application navigation,
// employee session, role-based access and logout.

public sealed class MainViewModel : ViewModelBase
{
    // ==========================================
    // DEPENDENCIES
    // ==========================================

    private readonly IAuthService _authService;

    private readonly CustomersViewModel _customersViewModel;

    private readonly CashierViewModel _cashierViewModel;

    private readonly DrinksViewModel _drinksViewModel;

    private readonly LogsViewModel _logsViewModel;

    private readonly ImportExportViewModel _importExportViewModel;

    private readonly SettingsViewModel _settingsViewModel;

    // ==========================================
    // BACKING FIELDS
    // ==========================================

    private NavigationSection _selectedSection;

    private ViewModelBase _currentViewModel;

    private bool _isLoggingOut;

    private string _logoutErrorMessage = string.Empty;

    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public MainViewModel(
        IAuthService authService,
        CustomersViewModel customersViewModel,
        CashierViewModel cashierViewModel,
        DrinksViewModel drinksViewModel,
        LogsViewModel logsViewModel,
        ImportExportViewModel importExportViewModel,
        SettingsViewModel settingsViewModel)
    {
        _authService = authService
            ?? throw new ArgumentNullException(
                nameof(authService));

        _customersViewModel = customersViewModel
            ?? throw new ArgumentNullException(
                nameof(customersViewModel));

        _cashierViewModel = cashierViewModel
            ?? throw new ArgumentNullException(
                nameof(cashierViewModel));

        _drinksViewModel = drinksViewModel
            ?? throw new ArgumentNullException(
                nameof(drinksViewModel));

        _logsViewModel = logsViewModel
            ?? throw new ArgumentNullException(
                nameof(logsViewModel));

        _importExportViewModel = importExportViewModel
            ?? throw new ArgumentNullException(nameof(importExportViewModel));

        _settingsViewModel = settingsViewModel
            ?? throw new ArgumentNullException(nameof(settingsViewModel));

        // Open POS as the initial application section.

        _selectedSection = NavigationSection.Pos;

        _currentViewModel = _cashierViewModel;

        LogoutCommand = new AsyncRelayCommand(
            _ => LogoutAsync(),
            _ => CanLogout());

        // Observe operation state across
        // all implemented application sections.

        _customersViewModel.PropertyChanged +=
            OnChildViewModelPropertyChanged;

        _cashierViewModel.PropertyChanged +=
            OnChildViewModelPropertyChanged;

        _drinksViewModel.PropertyChanged +=
            OnChildViewModelPropertyChanged;

        _logsViewModel.PropertyChanged +=
            OnChildViewModelPropertyChanged;

        _importExportViewModel.PropertyChanged +=
            OnChildViewModelPropertyChanged;

        _importExportViewModel.DataImported +=
            OnDataImported;

        // Successful drink management operations
        // invalidate the previously loaded POS catalog.

        _drinksViewModel.CatalogChanged +=
            OnDrinkCatalogChanged;

        _customersViewModel.CustomerChanged +=
            OnCustomerChanged;
    }

    // ==========================================
    // APPLICATION EVENTS
    // ==========================================

    public event EventHandler? LogoutSucceeded;

    // ==========================================
    // SESSION PROPERTIES
    // ==========================================

    public string CurrentEmployeeName =>
        _authService.CurrentEmployee?.EmployeeName
        ?? string.Empty;

    public bool IsManager =>
        _authService.HasPermission(UserRole.Manager);

    public bool IsCashier =>
        _authService.HasPermission(UserRole.Cashier) &&
        _authService.CurrentRole == UserRole.Cashier;

    public string CurrentRoleDisplay =>
        _authService.CurrentRole switch
        {
            UserRole.Cashier =>
                CoreResources.EmployeeRoleCashier,

            UserRole.Manager =>
                CoreResources.EmployeeRoleManager,

            _ => string.Empty
        };

    public string WindowTitle =>
        string.IsNullOrWhiteSpace(CurrentRoleDisplay)
            ? CoreResources.TitleApplication
            : $"{CoreResources.TitleApplication} - {CurrentRoleDisplay}";

    // ==========================================
    // APPLICATION OPERATION STATE
    // ==========================================

    public bool IsLoggingOut
    {
        get => _isLoggingOut;

        private set
        {
            if (SetProperty(
                    ref _isLoggingOut,
                    value))
            {
                RefreshOperationAvailability();
            }
        }
    }

    public bool IsShellEnabled =>
        _authService.IsAuthenticated &&
        !IsLoggingOut;

    // Track incompatible operations in
    // all existing application sections.

    public bool IsOperationInProgress =>
        _customersViewModel.IsBusy ||
        _cashierViewModel.IsBusy ||
        _drinksViewModel.IsBusy ||
        _logsViewModel.IsBusy ||
        _importExportViewModel.IsBusy;

    public bool IsNavigationEnabled =>
        IsShellEnabled &&
        !IsOperationInProgress;

    public bool CanCloseWindow =>
        !IsLoggingOut &&
        !IsOperationInProgress;

    public string LogoutErrorMessage
    {
        get => _logoutErrorMessage;

        private set => SetProperty(
            ref _logoutErrorMessage,
            value);
    }

    // ==========================================
    // ROLE-BASED NAVIGATION ACCESS
    // ==========================================

    // Available to both Cashier and Manager.

    public bool CanAccessPos =>
        _authService.HasPermission(UserRole.Cashier);

    public bool CanAccessCustomers =>
        _authService.HasPermission(UserRole.Cashier);

    // Available only to Manager.

    public bool CanAccessDrinks =>
        IsManager;

    public bool CanAccessLogs =>
        _logsViewModel.CanViewLogs;

    public bool CanAccessImportExport =>
        _importExportViewModel.CanImportExport;

    public bool CanAccessSettings =>
        _settingsViewModel.CanViewSettings;

    public bool CanNavigate(
        NavigationSection section)
    {
        if (!IsNavigationEnabled)
            return false;

        return section switch
        {
            NavigationSection.Pos =>
                CanAccessPos,

            NavigationSection.Customers =>
                CanAccessCustomers,

            NavigationSection.Drinks =>
                CanAccessDrinks,

            NavigationSection.Logs =>
                CanAccessLogs,

            NavigationSection.ImportExport =>
                CanAccessImportExport,

            NavigationSection.Settings =>
                CanAccessSettings,

            _ => false
        };
    }

    // ==========================================
    // NAVIGATION PROPERTIES
    // ==========================================

    public NavigationSection SelectedSection
    {
        get => _selectedSection;

        set
        {
            // Prevent unauthorized navigation
            // and navigation during busy operations.

            if (!CanNavigate(value))
                return;

            if (SetProperty(
                    ref _selectedSection,
                    value))
            {
                CurrentViewModel =
                    CreateSectionViewModel(value);

                OnPropertyChanged(
                    nameof(ActiveSectionTitle));

                // Loading remains inside the
                // corresponding presentation ViewModel.

                if (value == NavigationSection.Drinks)
                {
                    _ = EnsureDrinkCatalogLoadedAsync();
                }
                else if (value == NavigationSection.Logs)
                {
                    PendingLogsLoadTask = ReloadLogsAsync();
                }
                else if (value == NavigationSection.Settings)
                {
                    _settingsViewModel.RefreshPermissions();
                }
            }
        }
    }

    public ViewModelBase CurrentViewModel
    {
        get => _currentViewModel;

        private set => SetProperty(
            ref _currentViewModel,
            value);
    }

    public string ActiveSectionTitle =>
        GetSectionTitle(SelectedSection);

    // The host can await the automatic reload started by navigation.
    public Task PendingLogsLoadTask { get; private set; } = Task.CompletedTask;

    // ==========================================
    // AUDIT LOG LIFECYCLE
    // ==========================================

    private async Task ReloadLogsAsync()
    {
        try
        {
            // Re-read on every visit; other sections may have written audit events.
            await _logsViewModel.LoadAsync();
        }
        catch (Exception exception)
        {
            Trace.TraceError(
                "Audit log initialization failed: {0}",
                exception.GetType().Name);
        }
    }

    // ==========================================
    // DRINK MANAGEMENT LIFECYCLE
    // ==========================================

    private async Task EnsureDrinkCatalogLoadedAsync()
    {
        try
        {
            await _drinksViewModel.EnsureLoadedAsync();
        }
        catch (Exception exception)
        {
            // The child ViewModel owns
            // user-facing service feedback.

            Trace.TraceError(
                "Drink catalog initialization failed: {0}",
                exception.GetType().Name);
        }
    }

    private void OnDrinkCatalogChanged(
        object? sender,
        EventArgs e)
    {
        // Do not immediately reload the hidden POS
        // while a management operation is running.
        //
        // CashierView will reload its catalog
        // when it is hosted again.

        _cashierViewModel.InvalidateDrinkCatalog();
    }

    private void OnCustomerChanged(object? sender, EventArgs e)
    {
        // Revalidate the exact POS card when its view is hosted again.
        _cashierViewModel.InvalidateCustomerSelection();
    }

    private void OnDataImported(object? sender, EventArgs e)
    {
        // Imported records may change either catalog and the available customer/card data.
        // Refresh on the next visit rather than launching hidden-section work during import.
        // CustomersView already reloads its current search on each activation.
        _drinksViewModel.InvalidateCatalog();
        _cashierViewModel.InvalidateDrinkCatalog();
        _cashierViewModel.InvalidateCustomerSelection();
    }

    // ==========================================
    // LOGOUT COMMAND
    // ==========================================

    public AsyncRelayCommand LogoutCommand { get; }

    private bool CanLogout()
    {
        return IsShellEnabled &&
               !IsOperationInProgress;
    }

    private async Task LogoutAsync()
    {
        if (!CanLogout())
            return;

        IsLoggingOut = true;

        LogoutErrorMessage = string.Empty;

        bool signedOut = false;

        try
        {
            try
            {
                // Core owns authentication,
                // session cleanup and audit logging.

                var result =
                    await _authService.LogoutAsync();

                if (result.IsFailure)
                {
                    Trace.TraceWarning(
                        "The authentication service reported a logout failure.");
                }
            }
            catch (Exception exception)
            {
                Trace.TraceError(
                    "Logout failed: {0}",
                    exception.GetType().Name);
            }

            // Do not open a new login window
            // while the old session remains active.

            if (_authService.IsAuthenticated)
            {
                LogoutErrorMessage =
                    CoreResources.ErrorAuthFailed;

                return;
            }

            // Clear presentation state only after
            // the Core session has actually ended.

            ResetNavigationState();

            signedOut = true;
        }
        finally
        {
            IsLoggingOut = false;
        }

        if (signedOut)
        {
            LogoutSucceeded?.Invoke(
                this,
                EventArgs.Empty);
        }
    }

    // ==========================================
    // SESSION RESET
    // ==========================================

    private void ResetNavigationState()
    {
        // Clear all employee-specific
        // presentation state.

        _customersViewModel.RefreshPermissions();

        _cashierViewModel.RefreshPermissions();

        _drinksViewModel.RefreshPermissions();

        _logsViewModel.RefreshPermissions();

        _importExportViewModel.RefreshPermissions();

        _settingsViewModel.RefreshPermissions();

        SetProperty(
            ref _selectedSection,
            NavigationSection.Pos,
            nameof(SelectedSection));

        CurrentViewModel = _cashierViewModel;

        OnPropertyChanged(
            nameof(ActiveSectionTitle));

        RefreshSessionProperties();

        RefreshOperationAvailability();
    }

    private void RefreshSessionProperties()
    {
        OnPropertyChanged(
            nameof(CurrentEmployeeName));

        OnPropertyChanged(
            nameof(CurrentRoleDisplay));

        OnPropertyChanged(
            nameof(WindowTitle));

        OnPropertyChanged(
            nameof(IsManager));

        OnPropertyChanged(
            nameof(IsCashier));

        OnPropertyChanged(
            nameof(CanAccessPos));

        OnPropertyChanged(
            nameof(CanAccessCustomers));

        OnPropertyChanged(
            nameof(CanAccessDrinks));

        OnPropertyChanged(
            nameof(CanAccessLogs));

        OnPropertyChanged(
            nameof(CanAccessImportExport));

        OnPropertyChanged(
            nameof(CanAccessSettings));
    }

    // ==========================================
    // CHILD VIEWMODEL OPERATION TRACKING
    // ==========================================

    private void OnChildViewModelPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        // All implemented section ViewModels expose an IsBusy property.

        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName ==
                nameof(CashierViewModel.IsBusy))
        {
            RefreshOperationAvailability();
        }
    }

    private void RefreshOperationAvailability()
    {
        OnPropertyChanged(
            nameof(IsShellEnabled));

        OnPropertyChanged(
            nameof(IsOperationInProgress));

        OnPropertyChanged(
            nameof(IsNavigationEnabled));

        OnPropertyChanged(
            nameof(CanCloseWindow));

        LogoutCommand.RaiseCanExecuteChanged();
    }

    // ==========================================
    // SECTION TITLES
    // ==========================================

    private static string GetSectionTitle(
        NavigationSection section)
    {
        return section switch
        {
            NavigationSection.Pos =>
                CoreResources.TitleCashierPos,

            NavigationSection.Customers =>
                CoreResources.TitleCustomers,

            NavigationSection.Drinks =>
                CoreResources.TitleDrinks,

            NavigationSection.Logs =>
                CoreResources.TitleLogs,

            NavigationSection.ImportExport =>
                CoreResources.TitleImportExport,

            NavigationSection.Settings =>
                CoreResources.TitleSettings,

            _ => throw new ArgumentOutOfRangeException(
                nameof(section))
        };
    }

    // ==========================================
    // SECTION VIEWMODEL RESOLUTION
    // ==========================================

    private ViewModelBase CreateSectionViewModel(
        NavigationSection section)
    {
        return section switch
        {
            // Preserve the active POS ViewModel
            // during permitted navigation.

            NavigationSection.Pos =>
                _cashierViewModel,

            NavigationSection.Customers =>
                _customersViewModel,

            // Reuse the active employee session's
            // drink management ViewModel.

            NavigationSection.Drinks =>
                _drinksViewModel,

            // Reuse the audit log filters within the current employee session.
            NavigationSection.Logs =>
                _logsViewModel,

            // Reuse the selected file paths within the authenticated manager's session.
            NavigationSection.ImportExport =>
                _importExportViewModel,

            // Read-only settings reflect the current manager session.
            NavigationSection.Settings =>
                _settingsViewModel,

            _ => throw new ArgumentOutOfRangeException(
                nameof(section))
        };
    }
}