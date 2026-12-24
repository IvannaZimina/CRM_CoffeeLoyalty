using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Commands;
using CoffeeLoyalty.WPF.Helpers;

namespace CoffeeLoyalty.WPF.ViewModels;

// Represents a selectable catalog type filter.
// A null Value represents the complete catalog.

public sealed record DrinkTypeFilter(
    string? Value,
    string DisplayName);

// Coordinates Manager-only drink catalog management.
// Business validation, authorization and persistence remain in Core.

public sealed class DrinksViewModel : ViewModelBase
{
    // ==========================================
    // DEPENDENCIES
    // ==========================================

    private readonly IDrinkService _drinkService;

    private readonly IAuthService _authService;

    private readonly IDrinkDialogService _dialogService;

    // ==========================================
    // INTERNAL CATALOG
    // ==========================================

    // Contains all drinks, including inactive items.

    private readonly List<Drink> _catalog = new();

    // ==========================================
    // BACKING FIELDS
    // ==========================================

    private Drink? _selectedDrink;

    private DrinkTypeFilter? _selectedTypeFilter;

    private string _searchQuery = string.Empty;

    private string? _statusMessage;

    private string? _errorMessage;

    private bool _isBusy;

    private bool _isCatalogLoaded;

    private bool _isRefreshingTypeFilters;

    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public DrinksViewModel(
        IDrinkService drinkService,
        IAuthService authService,
        IDrinkDialogService dialogService)
    {
        _drinkService = drinkService
            ?? throw new ArgumentNullException(
                nameof(drinkService));

        _authService = authService
            ?? throw new ArgumentNullException(
                nameof(authService));

        _dialogService = dialogService
            ?? throw new ArgumentNullException(
                nameof(dialogService));

        // Catalog loading and refresh.

        LoadDrinksCommand = new AsyncRelayCommand(
            _ => RunAsync(
                employeeId => ReloadCatalogAsync(
                    employeeId,
                    SelectedDrink?.Id)),
            _ => CanManageDrinks);

        // Local search.

        SearchCommand = new RelayCommand(
            _ =>
            {
                if (CanManageDrinks)
                {
                    ApplyFilters(SelectedDrink?.Id);
                }
            },
            _ => CanManageDrinks);

        // Drink creation.

        AddDrinkCommand = new AsyncRelayCommand(
            _ => RunAsync(AddDrinkAsync),
            _ => CanManageDrinks);

        // Drink editing.

        EditDrinkCommand = new AsyncRelayCommand(
            _ => RunAsync(EditDrinkAsync),
            _ => CanEditDrink);

        // Availability management.

        ActivateDrinkCommand = new AsyncRelayCommand(
            _ => RunAsync(
                employeeId => SetDrinkStatusAsync(
                    employeeId,
                    true)),
            _ => CanActivateDrink);

        DeactivateDrinkCommand = new AsyncRelayCommand(
            _ => RunAsync(
                employeeId => SetDrinkStatusAsync(
                    employeeId,
                    false)),
            _ => CanDeactivateDrink);

        RebuildTypeFilters();
    }

    // ==========================================
    // OBSERVABLE COLLECTIONS
    // ==========================================

    // Filtered drinks displayed by the management view.

    public ObservableCollection<Drink> Drinks { get; }
        = new();

    // Available catalog type filters.

    public ObservableCollection<DrinkTypeFilter>
        DrinkTypes
    { get; } = new();

    // ==========================================
    // COMMANDS
    // ==========================================

    public AsyncRelayCommand LoadDrinksCommand { get; }

    public RelayCommand SearchCommand { get; }

    public AsyncRelayCommand AddDrinkCommand { get; }

    public AsyncRelayCommand EditDrinkCommand { get; }

    public AsyncRelayCommand ActivateDrinkCommand { get; }

    public AsyncRelayCommand DeactivateDrinkCommand { get; }

    // ==========================================
    // CATALOG CHANGE NOTIFICATION
    // ==========================================

    // Raised only after successful Core persistence.
    // Allows the application shell to invalidate the POS catalog.

    public event EventHandler? CatalogChanged;

    // ==========================================
    // SELECTED DRINK
    // ==========================================

    public Drink? SelectedDrink
    {
        get => _selectedDrink;

        set
        {
            // Accept only a row belonging to
            // the currently displayed collection.

            if (value is not null &&
                !Drinks.Contains(value))
            {
                return;
            }

            if (SetProperty(
                    ref _selectedDrink,
                    value))
            {
                OnPropertyChanged(nameof(HasSelectedDrink));

                RefreshCommands();
            }
        }
    }

    public bool HasSelectedDrink =>
        SelectedDrink is not null;

    // ==========================================
    // SEARCH
    // ==========================================

    public string SearchQuery
    {
        get => _searchQuery;

        set
        {
            if (SetProperty(
                    ref _searchQuery,
                    value ?? string.Empty) &&
                CanManageDrinks &&
                IsCatalogLoaded)
            {
                ApplyFilters(SelectedDrink?.Id);
            }
        }
    }

    // ==========================================
    // TYPE FILTER
    // ==========================================

    public DrinkTypeFilter? SelectedTypeFilter
    {
        get => _selectedTypeFilter;

        set
        {
            // A bound ComboBox may update its selection
            // while the available filters are rebuilt.

            if (_isRefreshingTypeFilters)
            {
                return;
            }

            if (value is not null &&
                !DrinkTypes.Contains(value))
            {
                return;
            }

            if (SetProperty(
                    ref _selectedTypeFilter,
                    value))
            {
                ApplyFilters(SelectedDrink?.Id);
            }
        }
    }

    // ==========================================
    // CATALOG STATE
    // ==========================================

    public int TotalDrinkCount => _catalog.Count;

    public int VisibleDrinkCount => Drinks.Count;

    public bool HasDrinks => Drinks.Count > 0;

    public bool IsEmpty => !HasDrinks;

    public bool IsCatalogLoaded
    {
        get => _isCatalogLoaded;

        private set
        {
            SetProperty(
                ref _isCatalogLoaded,
                value);
        }
    }

    // ==========================================
    // AUTHORIZATION
    // ==========================================

    public bool IsManager =>
        _authService.IsAuthenticated &&
        _authService.CurrentEmployee is not null &&
        _authService.HasPermission(UserRole.Manager);

    public bool CanManageDrinks =>
        IsManager && !IsBusy;

    public bool CanEditDrink =>
        CanManageDrinks &&
        SelectedDrink is not null;

    public bool CanActivateDrink =>
        CanEditDrink &&
        SelectedDrink?.IsActive == false;

    public bool CanDeactivateDrink =>
        CanEditDrink &&
        SelectedDrink?.IsActive == true;

    private bool IsSameManager(int employeeId)
    {
        return IsManager &&
               _authService.CurrentEmployee?.Id ==
                   employeeId;
    }

    // ==========================================
    // OPERATION STATE
    // ==========================================

    public bool IsBusy
    {
        get => _isBusy;

        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommands();
            }
        }
    }

    public string? StatusMessage
    {
        get => _statusMessage;

        private set
        {
            SetProperty(
                ref _statusMessage,
                value);
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;

        private set
        {
            if (SetProperty(
                    ref _errorMessage,
                    value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError =>
        !string.IsNullOrWhiteSpace(ErrorMessage);

    // ==========================================
    // PUBLIC LIFECYCLE
    // ==========================================

    public Task LoadAsync()
    {
        return LoadDrinksCommand.ExecuteAsync();
    }

    // Loads the catalog only when initial loading
    // has not yet completed successfully.

    public Task EnsureLoadedAsync()
    {
        if (IsCatalogLoaded)
        {
            return Task.CompletedTask;
        }

        return LoadAsync();
    }

    // The next visit reloads the catalog after an import commits new records.
    // Preserve the manager's current search and filters until that reload.
    public void InvalidateCatalog()
    {
        IsCatalogLoaded = false;
    }

    // Called by the application shell when
    // employee permissions or session state change.

    public void RefreshPermissions()
    {
        if (!IsManager)
        {
            ClearCatalog();

            StatusMessage = null;

            ErrorMessage = null;
        }

        RefreshCommands();
    }

    // ==========================================
    // COMMAND AVAILABILITY
    // ==========================================

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(IsManager));

        OnPropertyChanged(nameof(CanManageDrinks));

        OnPropertyChanged(nameof(CanEditDrink));

        OnPropertyChanged(nameof(CanActivateDrink));

        OnPropertyChanged(nameof(CanDeactivateDrink));

        LoadDrinksCommand.RaiseCanExecuteChanged();

        SearchCommand.RaiseCanExecuteChanged();

        AddDrinkCommand.RaiseCanExecuteChanged();

        EditDrinkCommand.RaiseCanExecuteChanged();

        ActivateDrinkCommand.RaiseCanExecuteChanged();

        DeactivateDrinkCommand.RaiseCanExecuteChanged();
    }

    // ==========================================
    // ASYNCHRONOUS OPERATION GUARD
    // ==========================================

    // One shared busy state prevents concurrent
    // loading, editing, activation and modal dialogs.

    private async Task RunAsync(
        Func<int, Task> action)
    {
        var employeeId =
            _authService.CurrentEmployee?.Id;

        if (!CanManageDrinks ||
            employeeId is null)
        {
            return;
        }

        IsBusy = true;

        StatusMessage = null;

        ErrorMessage = null;

        try
        {
            await action(employeeId.Value);
        }
        catch (Exception exception)
        {
            // Technical exception details are not
            // displayed directly to the employee.

            Trace.TraceError(
                "Drink presentation operation failed: {0}",
                exception.GetType().Name);

            if (IsSameManager(employeeId.Value))
            {
                ErrorMessage =
                    CoreResources.ErrorDrinkOperationFailed;
            }
        }
        finally
        {
            // Do not retain catalog state belonging
            // to a session that has already ended.

            if (!IsSameManager(employeeId.Value))
            {
                ClearCatalog();

                StatusMessage = null;

                ErrorMessage = null;
            }

            IsBusy = false;
        }
    }

    // ==========================================
    // CATALOG LOADING
    // ==========================================

    private async Task<bool> ReloadCatalogAsync(
        int employeeId,
        int? preferredDrinkId)
    {
        if (!IsSameManager(employeeId))
        {
            return false;
        }

        // Managers must see both active and inactive drinks.

        var result =
            await _drinkService.GetAllDrinksAsync();

        if (!IsSameManager(employeeId))
        {
            return false;
        }

        if (result.IsFailure ||
            result.Value is null)
        {
            ErrorMessage =
                result.ErrorMessage
                ?? CoreResources.ErrorDrinkOperationFailed;

            return false;
        }

        // Replace data only after successful loading.
        // Failed refreshes preserve the existing catalog.

        _catalog.Clear();

        _catalog.AddRange(result.Value);

        RebuildTypeFilters();

        ApplyFilters(preferredDrinkId);

        IsCatalogLoaded = true;

        if (!HasDrinks &&
            StatusMessage is null)
        {
            StatusMessage = CoreResources.MsgNoResults;
        }

        return true;
    }

    // ==========================================
    // TYPE FILTER MANAGEMENT
    // ==========================================

    private void RebuildTypeFilters()
    {
        string? previousType =
            _selectedTypeFilter?.Value;

        var availableTypes = GetAvailableDrinkTypes();

        _isRefreshingTypeFilters = true;

        try
        {
            DrinkTypes.Clear();

            // The synthetic All types option has
            // a null filter value, not a stored type.

            var allTypes = new DrinkTypeFilter(
                null,
                CoreResources.LblAllDrinkTypes);

            DrinkTypes.Add(allTypes);

            foreach (string type in availableTypes)
            {
                DrinkTypes.Add(
                    new DrinkTypeFilter(
                        type,
                        type));
            }

            _selectedTypeFilter = DrinkTypes
                .FirstOrDefault(
                    filter => string.Equals(
                        filter.Value,
                        previousType,
                        StringComparison.OrdinalIgnoreCase))
                ?? allTypes;

            OnPropertyChanged(nameof(SelectedTypeFilter));
        }
        finally
        {
            _isRefreshingTypeFilters = false;
        }
    }

    private IReadOnlyList<string> GetAvailableDrinkTypes()
    {
        return _catalog
            .Select(drink => drink.DrinkType)
            .Where(
                type => !string.IsNullOrWhiteSpace(type))
            .Select(type => type.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(
                type => type,
                StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    // ==========================================
    // LOCAL SEARCH AND FILTERING
    // ==========================================

    private void ApplyFilters(
        int? preferredDrinkId = null)
    {
        if (!IsManager)
        {
            return;
        }

        string query = SearchQuery.Trim();

        string? selectedType =
            SelectedTypeFilter?.Value;

        IEnumerable<Drink> filtered = _catalog;

        // Include both active and inactive drinks.

        if (!string.IsNullOrWhiteSpace(selectedType))
        {
            filtered = filtered.Where(
                drink => string.Equals(
                    drink.DrinkType,
                    selectedType,
                    StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = filtered.Where(
                drink =>
                    drink.DrinkName.Contains(
                        query,
                        StringComparison.OrdinalIgnoreCase)
                    ||
                    drink.DrinkType.Contains(
                        query,
                        StringComparison.OrdinalIgnoreCase));
        }

        var visibleDrinks = filtered
            .OrderBy(drink => drink.Id)
            .ToList();

        SelectedDrink = null;

        Drinks.Clear();

        foreach (var drink in visibleDrinks)
        {
            Drinks.Add(drink);
        }

        // Restore the selected row when it
        // remains visible under the current filters.

        if (preferredDrinkId.HasValue)
        {
            SelectedDrink = Drinks.FirstOrDefault(
                drink =>
                    drink.Id == preferredDrinkId.Value);
        }

        NotifyCatalogStateChanged();

        if (IsCatalogLoaded && !HasDrinks)
        {
            if (StatusMessage is null)
            {
                StatusMessage = CoreResources.MsgNoResults;
            }
        }
        else if (HasDrinks &&
                 StatusMessage == CoreResources.MsgNoResults)
        {
            StatusMessage = null;
        }
    }

    private void NotifyCatalogStateChanged()
    {
        OnPropertyChanged(nameof(TotalDrinkCount));

        OnPropertyChanged(nameof(VisibleDrinkCount));

        OnPropertyChanged(nameof(HasDrinks));

        OnPropertyChanged(nameof(IsEmpty));

        RefreshCommands();
    }

    // ==========================================
    // CREATE DRINK
    // ==========================================

    private async Task AddDrinkAsync(int employeeId)
    {
        if (!IsSameManager(employeeId))
        {
            return;
        }

        var input = _dialogService.ShowEditor(
            null,
            GetAvailableDrinkTypes());

        // Cancelled dialog does not modify anything.

        if (input is null ||
            !IsSameManager(employeeId))
        {
            return;
        }

        // Core assigns the new drink identity.

        var result =
            await _drinkService.AddDrinkAsync(input);

        if (!IsSameManager(employeeId))
        {
            return;
        }

        if (result.IsFailure ||
            result.Value is null)
        {
            ErrorMessage =
                result.ErrorMessage
                ?? CoreResources.ErrorDrinkOperationFailed;

            return;
        }

        var created = result.Value;

        // Reflect the successful operation locally
        // before attempting a full catalog refresh.

        UpdateCatalogItem(created);

        await RefreshAfterMutationAsync(
            employeeId,
            created.Id);
    }

    // ==========================================
    // EDIT DRINK
    // ==========================================

    private async Task EditDrinkAsync(int employeeId)
    {
        var selected = SelectedDrink;

        if (!IsSameManager(employeeId) ||
            selected is null)
        {
            return;
        }

        int selectedId = selected.Id;

        // Pass a detached copy to the dialog boundary.

        var initialDrink = CopyDrink(selected);

        var input = _dialogService.ShowEditor(
            initialDrink,
            GetAvailableDrinkTypes());

        if (input is null ||
            !IsSameManager(employeeId))
        {
            return;
        }

        // Editing must never change drink identity.

        if (input.Id != selectedId)
        {
            ErrorMessage =
                CoreResources.DrinkServiceInvalidDrinkData;

            return;
        }

        // UpdateAsync already persists drink name,
        // price, type, availability and image reference.

        var result =
            await _drinkService.UpdateDrinkAsync(input);

        if (!IsSameManager(employeeId))
        {
            return;
        }

        if (!Succeeded(result))
        {
            return;
        }

        // Replace the catalog row only after
        // the Core update succeeds.

        UpdateCatalogItem(CopyDrink(input));

        await RefreshAfterMutationAsync(
            employeeId,
            selectedId);
    }

    // ==========================================
    // ACTIVATE OR DEACTIVATE DRINK
    // ==========================================

    private async Task SetDrinkStatusAsync(
        int employeeId,
        bool isActive)
    {
        var selected = SelectedDrink;

        if (!IsSameManager(employeeId) ||
            selected is null ||
            selected.IsActive == isActive)
        {
            return;
        }

        string confirmationMessage = isActive
            ? CoreResources.DlgConfirmActivateDrink
            : CoreResources.DlgConfirmDeactivate;

        bool confirmed = _dialogService.Confirm(
            confirmationMessage,
            CoreResources.TitleConfirmation);

        if (!confirmed ||
            !IsSameManager(employeeId))
        {
            return;
        }

        int selectedId = selected.Id;

        var result =
            await _drinkService.SetActiveStatusAsync(
                selectedId,
                isActive);

        if (!IsSameManager(employeeId))
        {
            return;
        }

        if (!Succeeded(result))
        {
            return;
        }

        // Do not mutate the existing row before
        // successful Core persistence.

        var updated = CopyDrink(selected);

        updated.IsActive = isActive;

        UpdateCatalogItem(updated);

        await RefreshAfterMutationAsync(
            employeeId,
            selectedId);
    }

    // ==========================================
    // POST-PERSISTENCE REFRESH
    // ==========================================

    private async Task RefreshAfterMutationAsync(
        int employeeId,
        int drinkId)
    {
        if (!IsSameManager(employeeId))
        {
            return;
        }

        StatusMessage =
            CoreResources.MsgSavedSuccessfully;

        // Inform the host that the POS catalog
        // may now contain outdated data.

        NotifyCatalogChanged();

        try
        {
            bool refreshed = await ReloadCatalogAsync(
                employeeId,
                drinkId);

            if (!refreshed &&
                IsSameManager(employeeId))
            {
                ErrorMessage =
                    CoreResources.ErrorDrinkCatalogRefreshFailed;
            }
        }
        catch (Exception exception)
        {
            // A failed refresh must not be interpreted
            // as a failed or rolled-back committed write.

            Trace.TraceError(
                "Drink catalog refresh failed: {0}",
                exception.GetType().Name);

            if (IsSameManager(employeeId))
            {
                ErrorMessage =
                    CoreResources.ErrorDrinkCatalogRefreshFailed;
            }
        }
    }

    private void NotifyCatalogChanged()
    {
        try
        {
            CatalogChanged?.Invoke(
                this,
                EventArgs.Empty);
        }
        catch (Exception exception)
        {
            // A presentation notification failure
            // cannot reverse a committed Core operation.

            Trace.TraceError(
                "Drink catalog notification failed: {0}",
                exception.GetType().Name);
        }
    }

    // ==========================================
    // LOCAL CATALOG UPDATE
    // ==========================================

    private void UpdateCatalogItem(Drink drink)
    {
        int index = _catalog.FindIndex(
            existing => existing.Id == drink.Id);

        if (index >= 0)
        {
            _catalog[index] = drink;
        }
        else
        {
            _catalog.Add(drink);
        }

        RebuildTypeFilters();

        ApplyFilters(drink.Id);
    }

    // ==========================================
    // DETACHED DRINK COPY
    // ==========================================

    private static Drink CopyDrink(Drink source)
    {
        return new Drink(
            drinkName: source.DrinkName,
            drinkPrice: source.DrinkPrice,
            drinkType: source.DrinkType,
            isActive: source.IsActive,
            drinkImageLink: source.DrinkImageLink)
        {
            Id = source.Id
        };
    }

    // ==========================================
    // RESULT HANDLING
    // ==========================================

    private bool Succeeded(OperationResult result)
    {
        if (result.IsSuccess)
        {
            return true;
        }

        ErrorMessage =
            result.ErrorMessage
            ?? CoreResources.ErrorDrinkOperationFailed;

        return false;
    }

    // ==========================================
    // SESSION CLEANUP
    // ==========================================

    private void ClearCatalog()
    {
        SelectedDrink = null;

        _catalog.Clear();

        Drinks.Clear();

        SearchQuery = string.Empty;

        _selectedTypeFilter = null;

        IsCatalogLoaded = false;

        RebuildTypeFilters();

        NotifyCatalogStateChanged();
    }
}