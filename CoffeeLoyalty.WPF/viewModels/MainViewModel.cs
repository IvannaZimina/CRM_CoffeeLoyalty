using System;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.resources;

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

// Coordinates the main application navigation.
public sealed class MainViewModel : ViewModelBase
{
    private readonly CustomersViewModel _customersViewModel;

    private NavigationSection _selectedSection;
    private ViewModelBase _currentViewModel;

    public MainViewModel(
        IAuthService authService,
        CustomersViewModel customersViewModel)
    {
        ArgumentNullException.ThrowIfNull(authService);

        _customersViewModel = customersViewModel
            ?? throw new ArgumentNullException(nameof(customersViewModel));

        CurrentRoleDisplay = authService.CurrentRole switch
        {
            UserRole.Cashier => CoreResources.EmployeeRoleCashier,
            UserRole.Manager => CoreResources.EmployeeRoleManager,
            _ => string.Empty
        };

        // Open POS as the initial application section.
        _selectedSection = NavigationSection.Pos;
        _currentViewModel = CreateSectionViewModel(_selectedSection);
    }

    // ==========================================
    // SESSION PROPERTIES
    // ==========================================

    public string CurrentRoleDisplay { get; }

    public string WindowTitle =>
        string.IsNullOrWhiteSpace(CurrentRoleDisplay)
            ? CoreResources.TitleApplication
            : $"{CoreResources.TitleApplication} - {CurrentRoleDisplay}";

    // ==========================================
    // NAVIGATION PROPERTIES
    // ==========================================

    public NavigationSection SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (!Enum.IsDefined(value))
                return;

            if (SetProperty(ref _selectedSection, value))
            {
                CurrentViewModel = CreateSectionViewModel(value);
            }
        }
    }

    public ViewModelBase CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    // ==========================================
    // SECTION CREATION
    // ==========================================

    private ViewModelBase CreateSectionViewModel(
        NavigationSection section)
    {
        return section switch
        {
            NavigationSection.Pos =>
                new SectionPlaceholderViewModel(
                    CoreResources.TitleCashierPos),

            NavigationSection.Customers =>
                _customersViewModel,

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

            _ => throw new ArgumentOutOfRangeException(nameof(section))
        };
    }
}