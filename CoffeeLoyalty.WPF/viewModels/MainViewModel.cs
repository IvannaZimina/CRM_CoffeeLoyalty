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

    private NavigationSection _selectedSection;
    private ViewModelBase _currentViewModel;

    private bool _isLoggingOut;
    private string _logoutErrorMessage = string.Empty;

    public MainViewModel(
        IAuthService authService,
        CustomersViewModel customersViewModel)
    {
        _authService = authService
            ?? throw new ArgumentNullException(nameof(authService));

        _customersViewModel = customersViewModel
            ?? throw new ArgumentNullException(nameof(customersViewModel));

        // Open POS as the initial application section.
        _selectedSection = NavigationSection.Pos;
        _currentViewModel = CreateSectionViewModel(_selectedSection);

        LogoutCommand = new AsyncRelayCommand(
            _ => LogoutAsync(),
            _ => CanLogout());

        _customersViewModel.PropertyChanged +=
            OnCustomersViewModelPropertyChanged;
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
            UserRole.Cashier => CoreResources.EmployeeRoleCashier,
            UserRole.Manager => CoreResources.EmployeeRoleManager,
            _ => string.Empty
        };

    public string WindowTitle =>
        string.IsNullOrWhiteSpace(CurrentRoleDisplay)
            ? CoreResources.TitleApplication
            : $"{CoreResources.TitleApplication} - {CurrentRoleDisplay}";

    public bool IsLoggingOut
    {
        get => _isLoggingOut;
        private set
        {
            if (SetProperty(ref _isLoggingOut, value))
            {
                OnPropertyChanged(nameof(IsShellEnabled));

                LogoutCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsShellEnabled =>
        _authService.IsAuthenticated && !IsLoggingOut;

    public string LogoutErrorMessage
    {
        get => _logoutErrorMessage;
        private set => SetProperty(ref _logoutErrorMessage, value);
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

    // Checks whether the current employee
    // can navigate to the requested section.

    public bool CanNavigate(NavigationSection section)
    {
        if (!IsShellEnabled)
            return false;

        return section switch
        {
            NavigationSection.Pos => CanAccessPos,

            NavigationSection.Customers => CanAccessCustomers,

            NavigationSection.Drinks => CanAccessDrinks,

            NavigationSection.Logs => CanAccessLogs,

            NavigationSection.ImportExport => CanAccessImportExport,

            NavigationSection.Settings => CanAccessSettings,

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
            // Prevent navigation to unauthorized sections.
            if (!CanNavigate(value))
                return;

            if (SetProperty(ref _selectedSection, value))
            {
                CurrentViewModel = CreateSectionViewModel(value);

                OnPropertyChanged(nameof(ActiveSectionTitle));
            }
        }
    }

    public ViewModelBase CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public string ActiveSectionTitle =>
        GetSectionTitle(SelectedSection);

    // ==========================================
    // COMMANDS
    // ==========================================

    public AsyncRelayCommand LogoutCommand { get; }

    private bool CanLogout()
    {
        return IsShellEnabled &&
               !_customersViewModel.IsBusy;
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
                // Core owns authentication, session cleanup
                // and audit logging.

                var result = await _authService.LogoutAsync();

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
                LogoutErrorMessage = CoreResources.ErrorAuthFailed;
                return;
            }

            ResetNavigationState();

            signedOut = true;
        }
        finally
        {
            IsLoggingOut = false;
        }

        // Notify the application composition root
        // after session cleanup.

        if (signedOut)
        {
            LogoutSucceeded?.Invoke(this, EventArgs.Empty);
        }
    }

    // ==========================================
    // SESSION RESET
    // ==========================================

    private void ResetNavigationState()
    {
        _customersViewModel.RefreshPermissions();

        SetProperty(
            ref _selectedSection,
            NavigationSection.Pos,
            nameof(SelectedSection));

        CurrentViewModel =
            CreateSectionViewModel(NavigationSection.Pos);

        OnPropertyChanged(nameof(ActiveSectionTitle));

        RefreshSessionProperties();

        LogoutCommand.RaiseCanExecuteChanged();
    }

    private void RefreshSessionProperties()
    {
        // Refresh employee and role information.

        OnPropertyChanged(nameof(CurrentEmployeeName));
        OnPropertyChanged(nameof(CurrentRoleDisplay));
        OnPropertyChanged(nameof(WindowTitle));

        OnPropertyChanged(nameof(IsManager));
        OnPropertyChanged(nameof(IsCashier));
        OnPropertyChanged(nameof(IsShellEnabled));

        // Refresh navigation permissions.

        OnPropertyChanged(nameof(CanAccessPos));
        OnPropertyChanged(nameof(CanAccessCustomers));
        OnPropertyChanged(nameof(CanAccessDrinks));
        OnPropertyChanged(nameof(CanAccessLogs));
        OnPropertyChanged(nameof(CanAccessImportExport));
        OnPropertyChanged(nameof(CanAccessSettings));
    }

    private void OnCustomersViewModelPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        // Prevent logout while a customer operation is in progress.

        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName == nameof(CustomersViewModel.IsBusy))
        {
            LogoutCommand.RaiseCanExecuteChanged();
        }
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

            _ => throw new ArgumentOutOfRangeException(nameof(section))
        };
    }

    // ==========================================
    // SECTION CREATION
    // ==========================================

    private ViewModelBase CreateSectionViewModel(
        NavigationSection section)
    {
        // Reuse the existing implemented Customers section.

        if (section == NavigationSection.Customers)
        {
            return _customersViewModel;
        }

        // Use temporary placeholders for unfinished sections.

        return new SectionPlaceholderViewModel(
            GetSectionTitle(section));
    }
}