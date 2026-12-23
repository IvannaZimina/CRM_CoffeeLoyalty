
using System;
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

    private bool _isBusy;
    private string? _statusMessage;
    private string? _errorMessage;

    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public CashierViewModel(
        ICustomerService customerService,
        IBonusService bonusService,
        IAuthService authService,
        ICurrentEmployeeContext employeeContext,
        ICustomerDialogService customerDialogs)
    {
        _customerService = customerService
            ?? throw new ArgumentNullException(nameof(customerService));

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
    }

    // ==========================================
    // COMMANDS
    // ==========================================

    public AsyncRelayCommand FindCustomerCommand { get; }

    public RelayCommand ClearCustomerCommand { get; }

    public AsyncRelayCommand AddCustomerCommand { get; }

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
    }

    // ==========================================
    // ASYNCHRONOUS OPERATION HANDLING
    // ==========================================

    private async Task RunAsync(Func<Task> action)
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
                "POS customer operation failed: {0}",
                exception.GetType().Name);

            ErrorMessage =
                CoreResources.ErrorCustomerOperationFailed;
        }
        finally
        {
            if (!IsSameEmployee(employeeId))
            {
                ResetCustomerState();

                StatusMessage = null;
                ErrorMessage = null;
            }

            IsBusy = false;

            RefreshPermissions();
        }
    }
}
