
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Commands;
using CoffeeLoyalty.WPF.Helpers;

namespace CoffeeLoyalty.WPF.ViewModels;

// Coordinates POS presentation state and delegates
// business operations to Core services.
public sealed class CashierViewModel : ViewModelBase
{
    // ==========================================
    // DEPENDENCIES
    // ==========================================

    private readonly ICustomerService _customerService;
    private readonly IDrinkService _drinkService;
    private readonly IBonusService _bonusService;
    private readonly IAuthService _authService;
    private readonly ICurrentEmployeeContext _employeeContext;
    private readonly ICustomerDialogService _customerDialogs;

    // ==========================================
    // BACKING FIELDS
    // ==========================================

    private string _cardNumberQuery = string.Empty;

    private Customer? _selectedCustomer;
    private LoyaltyCard? _selectedCard;

    private string _selectedDrinkType =
        CoreResources.DrinkCategoryAll;

    private bool _isBusy;
    private string? _statusMessage;
    private string? _errorMessage;

    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public CashierViewModel(
        ICustomerService customerService,
        IDrinkService drinkService,
        IBonusService bonusService,
        IAuthService authService,
        ICurrentEmployeeContext employeeContext,
        ICustomerDialogService customerDialogs)
    {
        _customerService = customerService
            ?? throw new ArgumentNullException(nameof(customerService));

        _drinkService = drinkService
            ?? throw new ArgumentNullException(nameof(drinkService));

        _bonusService = bonusService
            ?? throw new ArgumentNullException(nameof(bonusService));

        _authService = authService
            ?? throw new ArgumentNullException(nameof(authService));

        _employeeContext = employeeContext
            ?? throw new ArgumentNullException(nameof(employeeContext));

        _customerDialogs = customerDialogs
            ?? throw new ArgumentNullException(nameof(customerDialogs));

        FindCustomerCommand = new AsyncRelayCommand(
            _ => RunAsync(FindCustomerAsync),
            _ => CanFindCustomer);

        ClearCustomerCommand = new RelayCommand(
            _ => ClearCustomer(),
            _ => CanClearCustomer);

        AddCustomerCommand = new AsyncRelayCommand(
            _ => RunAsync(AddCustomerAsync),
            _ => CanOperate);

        LoadDrinksCommand = new AsyncRelayCommand(
            _ => RunAsync(
                LoadDrinksAsync,
                CoreResources.StatusError),
            _ => CanOperate);

        FilterDrinksCommand = new RelayCommand(
            parameter =>
            {
                if (parameter is string drinkType &&
                    CanOperate)
                {
                    SelectedDrinkType = drinkType;
                }
            },
            parameter =>
                CanOperate &&
                parameter is string drinkType &&
                DrinkTypes.Contains(drinkType));

        DrinkTypes.Add(CoreResources.DrinkCategoryAll);
    }

    // ==========================================
    // COMMANDS
    // ==========================================

    public AsyncRelayCommand FindCustomerCommand { get; }

    public RelayCommand ClearCustomerCommand { get; }

    public AsyncRelayCommand AddCustomerCommand { get; }

    public AsyncRelayCommand LoadDrinksCommand { get; }

    public RelayCommand FilterDrinksCommand { get; }

    // ==========================================
    // DRINK COLLECTIONS
    // ==========================================

    public ObservableCollection<Drink> AvailableDrinks { get; }
        = new();

    public ObservableCollection<Drink> FilteredDrinks { get; }
        = new();

    public ObservableCollection<string> DrinkTypes { get; }
        = new();

    // ==========================================
    // DRINK FILTER STATE
    // ==========================================

    public string SelectedDrinkType
    {
        get => _selectedDrinkType;
        set
        {
            if (!CanOperate ||
                value is null ||
                !DrinkTypes.Contains(value))
            {
                return;
            }

            if (SetProperty(ref _selectedDrinkType, value))
                ApplyDrinkFilter();
        }
    }

    public bool HasAvailableDrinks =>
        AvailableDrinks.Count > 0;

    public bool HasFilteredDrinks =>
        FilteredDrinks.Count > 0;

    // ==========================================
    // CUSTOMER AND LOYALTY CARD STATE
    // ==========================================

    public string CardNumberQuery
    {
        get => _cardNumberQuery;
        set
        {
            if (IsBusy)
                return;

            if (SetProperty(
                ref _cardNumberQuery,
                value ?? string.Empty))
            {
                ClearSelectedCustomer();

                StatusMessage = null;
                ErrorMessage = null;

                RefreshCommands();
            }
        }
    }

    public Customer? SelectedCustomer
    {
        get => _selectedCustomer;
        private set
        {
            if (SetProperty(ref _selectedCustomer, value))
            {
                OnPropertyChanged(nameof(HasCustomer));
                OnPropertyChanged(nameof(AvailableBonuses));

                RefreshCommands();
            }
        }
    }

    public LoyaltyCard? SelectedCard
    {
        get => _selectedCard;
        private set
        {
            if (SetProperty(ref _selectedCard, value))
            {
                OnPropertyChanged(nameof(HasActiveCard));

                RefreshCommands();
            }
        }
    }

    public bool HasCustomer => SelectedCustomer is not null;

    public bool HasActiveCard =>
        SelectedCustomer?.IsActive == true &&
        SelectedCard?.IsActive == true;

    public int AvailableBonuses =>
        SelectedCustomer?.BonusBalance ?? 0;

    // ==========================================
    // EMPLOYEE SESSION AND AUTHORIZATION
    // ==========================================

    public int? EmployeeId => _employeeContext.EmployeeId;

    public bool IsAuthenticated =>
        _employeeContext.IsAuthenticated &&
        _authService.IsAuthenticated &&
        EmployeeId is > 0 &&
        _authService.CurrentEmployee?.Id == EmployeeId;

    public bool IsManager =>
        _authService.HasPermission(UserRole.Manager);

    public bool CanOperate =>
        !IsBusy &&
        IsAuthenticated &&
        _authService.HasPermission(UserRole.Cashier);

    public bool CanFindCustomer =>
        CanOperate &&
        !string.IsNullOrWhiteSpace(CardNumberQuery);

    public bool CanClearCustomer =>
        CanOperate &&
        (HasCustomer ||
         SelectedCard is not null ||
         !string.IsNullOrWhiteSpace(CardNumberQuery));

    // ==========================================
    // OPERATION STATUS
    // ==========================================

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                RefreshCommands();
        }
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(
            ref _statusMessage,
            value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError =>
        !string.IsNullOrWhiteSpace(ErrorMessage);

    // ==========================================
    // INITIALIZATION
    // ==========================================

    public Task LoadAsync()
    {
        return LoadDrinksCommand.ExecuteAsync();
    }

    // ==========================================
    // DRINK CATALOG LOADING
    // ==========================================

    private async Task LoadDrinksAsync()
    {
        int? employeeId = EmployeeId;

        var result =
            await _drinkService.GetAvailableDrinksAsync();

        if (!IsSameEmployee(employeeId))
            return;

        if (result.IsFailure ||
            result.Value is null)
        {
            ClearDrinkCatalog();

            ErrorMessage =
                result.ErrorMessage
                ?? CoreResources.StatusError;

            return;
        }

        AvailableDrinks.Clear();

        foreach (Drink drink in result.Value)
        {
            // Inactive drinks must not appear in the POS menu.
            if (drink.IsActive)
                AvailableDrinks.Add(drink);
        }

        RebuildDrinkTypes();
        ApplyDrinkFilter();

        OnPropertyChanged(nameof(HasAvailableDrinks));

        if (!HasAvailableDrinks)
            StatusMessage = CoreResources.MsgNoResults;

        RefreshCommands();
    }

    // ==========================================
    // DRINK TYPE FILTERING
    // ==========================================

    private void RebuildDrinkTypes()
    {
        string previousType = SelectedDrinkType;

        DrinkTypes.Clear();

        DrinkTypes.Add(CoreResources.DrinkCategoryAll);

        var availableTypes = AvailableDrinks
            .Select(drink => drink.DrinkType)
            .Where(type =>
                !string.IsNullOrWhiteSpace(type) &&
                !string.Equals(
                    type,
                    CoreResources.DrinkCategoryAll,
                    StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(
                type => type,
                StringComparer.OrdinalIgnoreCase);

        foreach (string type in availableTypes)
            DrinkTypes.Add(type);

        string selectedType = DrinkTypes
            .FirstOrDefault(type =>
                string.Equals(
                    type,
                    previousType,
                    StringComparison.OrdinalIgnoreCase))
            ?? CoreResources.DrinkCategoryAll;

        SetProperty(
            ref _selectedDrinkType,
            selectedType,
            nameof(SelectedDrinkType));
    }

    private void ApplyDrinkFilter()
    {
        FilteredDrinks.Clear();

        bool showAll = string.Equals(
            SelectedDrinkType,
            CoreResources.DrinkCategoryAll,
            StringComparison.OrdinalIgnoreCase);

        foreach (Drink drink in AvailableDrinks)
        {
            if (showAll ||
                string.Equals(
                    drink.DrinkType,
                    SelectedDrinkType,
                    StringComparison.OrdinalIgnoreCase))
            {
                FilteredDrinks.Add(drink);
            }
        }

        OnPropertyChanged(nameof(HasFilteredDrinks));
    }

    private void ClearDrinkCatalog()
    {
        AvailableDrinks.Clear();
        FilteredDrinks.Clear();

        DrinkTypes.Clear();
        DrinkTypes.Add(CoreResources.DrinkCategoryAll);

        SetProperty(
            ref _selectedDrinkType,
            CoreResources.DrinkCategoryAll,
            nameof(SelectedDrinkType));

        OnPropertyChanged(nameof(HasAvailableDrinks));
        OnPropertyChanged(nameof(HasFilteredDrinks));
    }

    // ==========================================
    // CUSTOMER LOOKUP
    // ==========================================

    private async Task FindCustomerAsync()
    {
        ClearSelectedCustomer();

        if (!int.TryParse(
                CardNumberQuery.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int cardId) ||
            cardId <= 0)
        {
            ErrorMessage =
                CoreResources.ErrorCustomerInvalidInput;

            return;
        }

        await LoadCustomerByCardAsync(cardId);
    }

    private async Task LoadCustomerByCardAsync(int cardId)
    {
        int? employeeId = EmployeeId;

        var customerResult =
            await _customerService.GetCustomerByCardAsync(cardId);

        if (!IsSameEmployee(employeeId))
            return;

        if (customerResult.IsFailure ||
            customerResult.Value is null)
        {
            ErrorMessage =
                customerResult.ErrorMessage
                ?? CoreResources.CustomerNotFound;

            return;
        }

        Customer customer = customerResult.Value;

        var cardsResult =
            await _customerService.GetCustomerCardsAsync(customer.Id);

        if (!IsSameEmployee(employeeId))
            return;

        if (cardsResult.IsFailure ||
            cardsResult.Value is null)
        {
            ErrorMessage =
                cardsResult.ErrorMessage
                ?? CoreResources.ErrorCustomerOperationFailed;

            return;
        }

        LoyaltyCard? card = cardsResult.Value.FirstOrDefault(
            item => item.Id == cardId &&
                    item.CustomerId == customer.Id);

        if (card is null)
        {
            ErrorMessage = CoreResources.CardNotFound;
            return;
        }

        // Core remains responsible for loyalty eligibility.
        var eligibilityResult =
            _bonusService.CanUseBonuses(customer, card);

        if (eligibilityResult.IsFailure)
        {
            ErrorMessage =
                eligibilityResult.ErrorMessage
                ?? CoreResources.ErrorCustomerInactive;

            return;
        }

        SelectedCustomer = customer;
        SelectedCard = card;

        SetProperty(
            ref _cardNumberQuery,
            card.Id.ToString(CultureInfo.InvariantCulture),
            nameof(CardNumberQuery));

        RefreshCommands();
    }

    // ==========================================
    // CUSTOMER REGISTRATION
    // ==========================================

    private async Task AddCustomerAsync()
    {
        int? employeeId = EmployeeId;

        CustomerInput? input =
            _customerDialogs.ShowEditor(null);

        // Closing the dialog does not modify the current customer.
        if (input is null)
            return;

        if (!IsSameEmployee(employeeId))
            return;

        var result =
            await _customerService.RegisterCustomerAsync(
                input.CustomerName,
                input.BirthDate);

        if (!IsSameEmployee(employeeId))
            return;

        if (result.IsFailure ||
            result.Value is null)
        {
            ErrorMessage =
                result.ErrorMessage
                ?? CoreResources.ErrorCustomerOperationFailed;

            return;
        }

        // Registration and first card issuance are handled by Core.
        LoyaltyCard card = result.Value;

        StatusMessage =
            CoreResources.MsgSavedSuccessfully;

        ClearSelectedCustomer();

        SetProperty(
            ref _cardNumberQuery,
            card.Id.ToString(CultureInfo.InvariantCulture),
            nameof(CardNumberQuery));

        // Automatically select the newly registered customer.
        await LoadCustomerByCardAsync(card.Id);
    }

    // ==========================================
    // CUSTOMER RESET
    // ==========================================

    private void ClearCustomer()
    {
        if (!CanClearCustomer)
            return;

        ResetCustomerState();

        StatusMessage = null;
        ErrorMessage = null;

        RefreshCommands();
    }

    private void ClearSelectedCustomer()
    {
        SelectedCard = null;
        SelectedCustomer = null;
    }

    private void ResetCustomerState()
    {
        ClearSelectedCustomer();

        SetProperty(
            ref _cardNumberQuery,
            string.Empty,
            nameof(CardNumberQuery));
    }

    // ==========================================
    // SESSION LIFECYCLE
    // ==========================================

    private bool IsSameEmployee(int? employeeId)
    {
        return employeeId.HasValue &&
               IsAuthenticated &&
               EmployeeId == employeeId &&
               _authService.HasPermission(UserRole.Cashier);
    }

    public void RefreshPermissions()
    {
        if (!IsAuthenticated ||
            !_authService.HasPermission(UserRole.Cashier))
        {
            ResetCustomerState();
            ClearDrinkCatalog();

            StatusMessage = null;
            ErrorMessage = null;
        }

        OnPropertyChanged(nameof(EmployeeId));
        OnPropertyChanged(nameof(IsAuthenticated));
        OnPropertyChanged(nameof(IsManager));

        RefreshCommands();
    }

    // ==========================================
    // COMMAND STATE
    // ==========================================

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(CanOperate));
        OnPropertyChanged(nameof(CanFindCustomer));
        OnPropertyChanged(nameof(CanClearCustomer));

        FindCustomerCommand.RaiseCanExecuteChanged();
        ClearCustomerCommand.RaiseCanExecuteChanged();
        AddCustomerCommand.RaiseCanExecuteChanged();
        LoadDrinksCommand.RaiseCanExecuteChanged();
        FilterDrinksCommand.RaiseCanExecuteChanged();
    }

    // ==========================================
    // ASYNCHRONOUS OPERATION HANDLING
    // ==========================================

    private async Task RunAsync(
        Func<Task> action,
        string? failureMessage = null)
    {
        if (!CanOperate)
            return;

        int? employeeId = EmployeeId;

        IsBusy = true;

        StatusMessage = null;
        ErrorMessage = null;

        try
        {
            await action();
        }
        catch (Exception exception)
        {
            Trace.TraceError(
                "POS operation failed: {0}",
                exception.GetType().Name);

            ErrorMessage =
                failureMessage
                ?? CoreResources.ErrorCustomerOperationFailed;
        }
        finally
        {
            if (!IsSameEmployee(employeeId))
            {
                ResetCustomerState();
                ClearDrinkCatalog();

                StatusMessage = null;
                ErrorMessage = null;
            }

            IsBusy = false;

            RefreshPermissions();
        }
    }
}
