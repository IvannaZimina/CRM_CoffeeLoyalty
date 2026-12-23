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
    private readonly IAuthService _authService;

    private readonly CustomersViewModel _customersViewModel;

    private readonly CashierViewModel _cashierViewModel;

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
        CashierViewModel cashierViewModel)
    {
        _authService = authService
            ?? throw new ArgumentNullException(nameof(authService));

        _customersViewModel = customersViewModel
            ?? throw new ArgumentNullException(nameof(customersViewModel));

        _cashierViewModel = cashierViewModel
            ?? throw new ArgumentNullException(nameof(cashierViewModel));

        // Open the implemented POS as the
        // initial application section.
        _selectedSection = NavigationSection.Pos;

        _currentViewModel = _cashierViewModel;

        LogoutCommand = new AsyncRelayCommand(
            _ => LogoutAsync(),
            _ => CanLogout());

        // Observe customer and POS operation state.
        _customersViewModel.PropertyChanged +=
            OnChildViewModelPropertyChanged;

        _cashierViewModel.PropertyChanged +=
            OnChildViewModelPropertyChanged;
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
            if (SetProperty(ref _isLoggingOut, value))
            {
                RefreshOperationAvailability();
            }
        }
    }

    public bool IsShellEnabled =>
        _authService.IsAuthenticated &&
        !IsLoggingOut;

    // Customer or POS operations may be running
    // independently of the current application section.
    public bool IsOperationInProgress =>
        _customersViewModel.IsBusy ||
        _cashierViewModel.IsBusy;

    // Disable navigation while an incompatible
    // operation is in progress.
    public bool IsNavigationEnabled =>
        IsShellEnabled &&
        !IsOperationInProgress;

    // Prevent closing the application during
    // checkout, customer operations or session cleanup.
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
        IsManager;

    public bool CanAccessImportExport =>
        IsManager;

    public bool CanAccessSettings =>
        IsManager;

    public bool CanNavigate(NavigationSection section)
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
            // Prevent navigation to unauthorized sections
            // or during incompatible operations.
            if (!CanNavigate(value))
                return;

            if (SetProperty(ref _selectedSection, value))
            {
                CurrentViewModel =
                    CreateSectionViewModel(value);

                OnPropertyChanged(
                    nameof(ActiveSectionTitle));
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

            // Clear state only after the Core session
            // has actually ended.
            ResetNavigationState();

            signedOut = true;
        }
        finally
        {
            IsLoggingOut = false;
        }

        // Notify the application composition root
        // after successful session cleanup.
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
        // Refresh permissions and clear
        // employee-specific customer state.
        _customersViewModel.RefreshPermissions();

        // Clear POS cart, customer, bonus,
        // catalog and purchase-result state.
        _cashierViewModel.RefreshPermissions();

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
        // Refresh employee and role information.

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

        // Refresh navigation permissions.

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
        // Both CustomersViewModel and CashierViewModel
        // expose an IsBusy property.
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName == nameof(CashierViewModel.IsBusy))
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
            // Reuse the same POS ViewModel so the active
            // cart and customer remain intact during navigation.
            NavigationSection.Pos =>
                _cashierViewModel,

            // Reuse the existing Customers section.
            NavigationSection.Customers =>
                _customersViewModel,

            // Preserve placeholders for unfinished sections.
            NavigationSection.Drinks =>
                new SectionPlaceholderViewModel(
                    CoreResources.TitleDrinks),

            NavigationSection.Logs =>
                new SectionPlaceholderViewModel(
                    CoreResources.TitleLogs),

            NavigationSection.ImportExport =>
                new SectionPlaceholderViewModel(
                    CoreResources.TitleImportExport),

            NavigationSection.Settings =>
                new SectionPlaceholderViewModel(
                    CoreResources.TitleSettings),

            _ => throw new ArgumentOutOfRangeException(
                nameof(section))
        };
    }
}