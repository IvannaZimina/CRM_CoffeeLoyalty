using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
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

// Coordinates POS presentation state and delegates business operations to Core.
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
    private readonly IPurchaseService _purchaseService;
    private readonly Action<PurchaseResult> _showPurchaseConfirmation;
    private readonly Action<string> _showCheckoutError;

    // ==========================================
    // BACKING FIELDS
    // ==========================================

    private string _cardNumberQuery = string.Empty;

    // Authorized customer and card for the current purchase.
    private Customer? _selectedCustomer;
    private LoyaltyCard? _selectedCard;

    // Display-only lookup results, including rejected cards.
    private Customer? _foundCustomer;
    private IReadOnlyDictionary<int, string>? _categoryNames;
    private LoyaltyCard? _foundCard;
    private string? _customerLookupError;

    private string _selectedDrinkType =
        CoreResources.DrinkCategoryAll;

    private bool _useBonuses;
    private int _pointsToRedeem;
    private int _maxRedeemableBonuses;

    private decimal _bonusDiscount;
    private decimal _finalTotal;
    private int _estimatedBonusPoints;

    private bool _isBusy;
    private bool _isDrinkCatalogLoaded;
    private bool _requiresCatalogRefresh;
    private bool _requiresCustomerRefresh;
    private bool _isReconcilingCart;

    private string? _statusMessage;
    private string? _errorMessage;

    private PurchaseResult? _lastPurchaseResult;

    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public CashierViewModel(
        ICustomerService customerService,
        IDrinkService drinkService,
        IBonusService bonusService,
        IAuthService authService,
        ICurrentEmployeeContext employeeContext,
        ICustomerDialogService customerDialogs,
        IPurchaseService purchaseService,
        Action<PurchaseResult> showPurchaseConfirmation,
        Action<string> showCheckoutError)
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

        _purchaseService = purchaseService
            ?? throw new ArgumentNullException(nameof(purchaseService));

        _showPurchaseConfirmation = showPurchaseConfirmation
            ?? throw new ArgumentNullException(nameof(showPurchaseConfirmation));

        _showCheckoutError = showCheckoutError
            ?? throw new ArgumentNullException(nameof(showCheckoutError));

        // Customer commands.

        FindCustomerCommand = new AsyncRelayCommand(
            _ => RunAsync(FindCustomerAsync),
            _ => CanFindCustomer);

        ClearCustomerCommand = new RelayCommand(
            _ => ClearCustomer(),
            _ => CanClearCustomer);

        AddCustomerCommand = new AsyncRelayCommand(
            _ => RunAsync(AddCustomerAsync),
            _ => CanOperate);

        // Drink catalog commands.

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

        // Cart commands.

        AddToCartCommand = new RelayCommand(
            parameter => AddToCart(parameter),
            parameter => CanAddToCart(parameter));

        IncreaseQuantityCommand = new RelayCommand(
            parameter => IncreaseQuantity(parameter),
            parameter => CanIncreaseQuantity(parameter));

        DecreaseQuantityCommand = new RelayCommand(
            parameter => DecreaseQuantity(parameter),
            parameter => CanModifyCartItem(parameter));

        RemoveFromCartCommand = new RelayCommand(
            parameter => RemoveFromCart(parameter),
            parameter => CanModifyCartItem(parameter));

        ClearCartCommand = new RelayCommand(
            _ => ClearCart(),
            _ => CanOperate && HasCartItems);

        RedeemMaxBonusesCommand = new RelayCommand(
            _ => RedeemMaxBonuses(),
            _ => CanRedeemBonuses);

        CheckoutCommand = new AsyncRelayCommand(
            _ => RunAsync(
                CheckoutAsync,
                CoreResources.ErrorPurchaseProcessingFailed),
            _ => CanCheckout);

        // Refresh totals whenever the cart changes.

        CartItems.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasCartItems));
            OnPropertyChanged(nameof(Subtotal));

            if (!_isReconcilingCart)
            {
                RecalculateTotals();

                RefreshCommands();
            }
        };

        // Default drink filter.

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

    public RelayCommand AddToCartCommand { get; }

    public RelayCommand IncreaseQuantityCommand { get; }

    public RelayCommand DecreaseQuantityCommand { get; }

    public RelayCommand RemoveFromCartCommand { get; }

    public RelayCommand ClearCartCommand { get; }

    public RelayCommand RedeemMaxBonusesCommand { get; }

    public AsyncRelayCommand CheckoutCommand { get; }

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
    // CART STATE
    // ==========================================

    public ObservableCollection<CartItem> CartItems { get; }
        = new();

    public bool HasCartItems =>
        CartItems.Count > 0;

    // Each line subtotal is calculated by the Core model.

    public decimal Subtotal =>
        CartItems.Sum(item => item.Subtotal);

    // ==========================================
    // BONUS REDEMPTION STATE
    // ==========================================

    public bool UseBonuses
    {
        get => _useBonuses;

        set
        {
            if (!CanOperate)
                return;

            if (value && !CanRedeemBonuses)
            {
                OnPropertyChanged(nameof(UseBonuses));
                return;
            }

            if (SetProperty(ref _useBonuses, value))
            {
                RecalculateTotals();

                RefreshCommands();
            }
        }
    }

    public int PointsToRedeem
    {
        get => _pointsToRedeem;

        set
        {
            if (!CanOperate ||
                !UseBonuses ||
                !CanRedeemBonuses)
            {
                OnPropertyChanged(nameof(PointsToRedeem));
                return;
            }

            // Restrict input to the maximum calculated by Core.

            int allowedValue = Math.Clamp(
                value,
                0,
                MaxRedeemableBonuses);

            bool changed = SetProperty(
                ref _pointsToRedeem,
                allowedValue);

            if (!changed && value != allowedValue)
                OnPropertyChanged(nameof(PointsToRedeem));

            if (changed)
            {
                RecalculateTotals();

                RefreshCommands();
            }
        }
    }

    public int MaxRedeemableBonuses
    {
        get => _maxRedeemableBonuses;

        private set
        {
            if (SetProperty(ref _maxRedeemableBonuses, value))
            {
                OnPropertyChanged(nameof(CanRedeemBonuses));
                OnPropertyChanged(nameof(HasLowerRedemptionLimit));
            }
        }
    }

    // Only show a separate order limit when it differs from the available balance.
    public bool HasLowerRedemptionLimit =>
        MaxRedeemableBonuses > 0 && MaxRedeemableBonuses < AvailableBonuses;

    public bool CanRedeemBonuses =>
        CanOperate &&
        HasActiveCard &&
        HasCartItems &&
        MaxRedeemableBonuses > 0;

    // Max is a one-time shortcut, not a persistent redemption mode.
    // Reuse the same eligibility, clamping and Core validation as manual input.
    private void RedeemMaxBonuses()
    {
        if (!CanRedeemBonuses)
            return;

        UseBonuses = true;
        PointsToRedeem = MaxRedeemableBonuses;
    }

    // ==========================================
    // PURCHASE TOTALS AND RESULT
    // ==========================================

    public decimal BonusDiscount
    {
        get => _bonusDiscount;

        private set => SetProperty(
            ref _bonusDiscount,
            value);
    }

    public decimal FinalTotal
    {
        get => _finalTotal;

        private set => SetProperty(
            ref _finalTotal,
            value);
    }

    public int EstimatedBonusPoints
    {
        get => _estimatedBonusPoints;

        private set => SetProperty(
            ref _estimatedBonusPoints,
            value);
    }

    public PurchaseResult? LastPurchaseResult
    {
        get => _lastPurchaseResult;

        private set => SetProperty(
            ref _lastPurchaseResult,
            value);
    }

    public bool CanCheckout =>
        CanOperate &&
        !_requiresCatalogRefresh &&
        !_requiresCustomerRefresh &&
        HasCartItems &&
        !HasRejectedCustomer;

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

    // Authorized customer for the current purchase.

    public Customer? SelectedCustomer
    {
        get => _selectedCustomer;

        private set
        {
            if (SetProperty(ref _selectedCustomer, value))
            {
                OnPropertyChanged(nameof(HasCustomer));
                OnPropertyChanged(nameof(AvailableBonuses));
                OnPropertyChanged(nameof(HasLowerRedemptionLimit));
                OnPropertyChanged(nameof(HasActiveCard));

                RecalculateTotals();

                RefreshCommands();
            }
        }
    }

    // Authorized loyalty card for the current purchase.

    public LoyaltyCard? SelectedCard
    {
        get => _selectedCard;

        private set
        {
            if (SetProperty(ref _selectedCard, value))
            {
                OnPropertyChanged(nameof(HasActiveCard));

                RecalculateTotals();

                RefreshCommands();
            }
        }
    }

    public bool HasCustomer =>
        SelectedCustomer is not null;

    public bool HasActiveCard =>
        SelectedCustomer?.IsActive == true &&
        SelectedCard?.IsActive == true;

    public int AvailableBonuses =>
        SelectedCustomer?.BonusBalance ?? 0;

    // ==========================================
    // DISPLAY-ONLY CUSTOMER LOOKUP STATE
    // ==========================================

    // Found customers and cards may be displayed even when
    // they are not eligible for the current purchase.

    public IReadOnlyDictionary<int, string>? CategoryNames
    {
        get => _categoryNames;
        private set => SetProperty(ref _categoryNames, value);
    }

    public Customer? FoundCustomer =>
        _foundCustomer;

    public LoyaltyCard? FoundCard =>
        _foundCard;

    public bool HasFoundCustomer =>
        FoundCustomer is not null &&
        FoundCard is not null;

    public string? CustomerLookupError
    {
        get => _customerLookupError;

        private set
        {
            if (SetProperty(ref _customerLookupError, value))
            {
                OnPropertyChanged(nameof(HasCustomerLookupError));
                OnPropertyChanged(nameof(HasRejectedCustomer));
                OnPropertyChanged(nameof(HasGlobalError));

                RefreshCommands();
            }
        }
    }

    public bool HasCustomerLookupError =>
        !string.IsNullOrWhiteSpace(CustomerLookupError);

    public bool HasRejectedCustomer =>
        HasFoundCustomer &&
        HasCustomerLookupError;

    private void SetFoundCustomer(
        Customer? customer,
        LoyaltyCard? card)
    {
        _foundCustomer = customer;
        _foundCard = card;

        OnPropertyChanged(nameof(FoundCustomer));
        OnPropertyChanged(nameof(FoundCard));
        OnPropertyChanged(nameof(HasFoundCustomer));
        OnPropertyChanged(nameof(HasRejectedCustomer));
    }

    private void ReportCustomerLookupError(string message)
    {
        CustomerLookupError = message;

        ErrorMessage = message;
    }

    // ==========================================
    // EMPLOYEE SESSION AND AUTHORIZATION
    // ==========================================

    public int? EmployeeId =>
        _employeeContext.EmployeeId;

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
         HasFoundCustomer ||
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
            {
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(HasGlobalError));
            }
        }
    }

    public bool HasError =>
        !string.IsNullOrWhiteSpace(ErrorMessage);

    // Customer lookup errors are already displayed
    // in the CustomerPanel.

    public bool HasGlobalError =>
        HasError &&
        !string.Equals(
            ErrorMessage,
            CustomerLookupError,
            StringComparison.Ordinal);

    // ==========================================
    // INITIALIZATION
    // ==========================================

    // Explicit reload remains available for refreshing the catalog.

    public Task LoadAsync()
    {
        return LoadDrinksCommand.ExecuteAsync();
    }

    // Called by the view each time it is hosted.
    // Failed catalog requests can be retried.

    public async Task EnsureLoadedAsync()
    {
        if (!CanOperate)
            return;

        if (!_isDrinkCatalogLoaded)
            await LoadAsync();

        if (_requiresCustomerRefresh && CanOperate)
            await RunAsync(RefreshCustomerSelectionAsync);
    }

    // Committed customer changes may invalidate the selected POS card.
    // The cart is preserved; checkout waits for the current card lookup.
    public void InvalidateCustomerSelection()
    {
        if (FoundCard is null && SelectedCard is null && !_requiresCustomerRefresh)
            return;

        _requiresCustomerRefresh = true;
        RefreshCommands();
    }

    private async Task RefreshCustomerSelectionAsync()
    {
        bool useBonuses = UseBonuses;
        int previousPoints = PointsToRedeem;
        int? employeeId = EmployeeId;

        try
        {
            // Reuse the same exact-card lookup and Core eligibility checks as manual search.
            await FindCustomerAsync();
            if (!IsSameEmployee(employeeId))
                return;

            // A failed lookup must not silently turn a loyalty purchase into a walk-in order.
            _requiresCustomerRefresh = !HasFoundCustomer &&
                !string.IsNullOrWhiteSpace(CardNumberQuery);

            // Restore redemption only if still permitted by the refreshed Core data.
            if (HasActiveCard && HasCartItems && useBonuses && MaxRedeemableBonuses > 0)
            {
                SetProperty(ref _useBonuses, true, nameof(UseBonuses));
                SetProperty(ref _pointsToRedeem,
                    Math.Min(previousPoints, MaxRedeemableBonuses), nameof(PointsToRedeem));
                RecalculateTotals();
            }

            if (HasActiveCard && previousPoints != PointsToRedeem)
                StatusMessage = CoreResources.MsgCustomerBonusSelectionUpdated;
        }
        catch
        {
            _requiresCustomerRefresh = true;
            throw;
        }
        finally
        {
            RefreshCommands();
        }
    }

    // Called after a committed catalog change in the manager screen.
    // Preserve the draft purchase but prohibit checkout until refreshed.
    public void InvalidateDrinkCatalog()
    {
        _requiresCatalogRefresh = true;

        ClearDrinkCatalog();

        RefreshCommands();
    }

    // ==========================================
    // DRINK CATALOG LOADING
    // ==========================================

    private async Task LoadDrinksAsync()
    {
        _isDrinkCatalogLoaded = false;
        _requiresCatalogRefresh = true;

        int? employeeId = EmployeeId;

        var result = await GetAvailableDrinksForReloadAsync();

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

        ReconcileCartWithCatalog();

        _isDrinkCatalogLoaded = true;
        _requiresCatalogRefresh = false;

        if (!HasAvailableDrinks && StatusMessage is null)
            StatusMessage = CoreResources.MsgNoResults;

        RefreshCommands();
    }

    private async Task<OperationResult<IReadOnlyList<Drink>>>
        GetAvailableDrinksForReloadAsync()
    {
        try
        {
            return await _drinkService.GetAvailableDrinksAsync();
        }
        catch
        {
            ClearDrinkCatalog();
            throw;
        }
    }

    // Keep quantities of available drinks and reflect the current catalog.
    // Calculate totals once, after all cart lines have been reconciled.
    private void ReconcileCartWithCatalog()
    {
        bool cartChanged = false;

        _isReconcilingCart = true;
        try
        {
            for (int index = CartItems.Count - 1; index >= 0; index--)
            {
                CartItem existingItem = CartItems[index];

                Drink? currentDrink = AvailableDrinks.FirstOrDefault(
                    drink => drink.Id == existingItem.Drink.Id &&
                             drink.IsActive);

                if (currentDrink is null)
                {
                    CartItems.RemoveAt(index);
                    cartChanged = true;
                    continue;
                }

                Drink previousDrink = existingItem.Drink;

                if (previousDrink.DrinkName == currentDrink.DrinkName &&
                    previousDrink.DrinkPrice == currentDrink.DrinkPrice &&
                    previousDrink.DrinkType == currentDrink.DrinkType &&
                    previousDrink.DrinkImageLink == currentDrink.DrinkImageLink &&
                    previousDrink.IsActive == currentDrink.IsActive)
                {
                    continue;
                }

                CartItems[index] = new CartItem(
                    currentDrink,
                    existingItem.Quantity);

                cartChanged = true;
            }
        }
        finally
        {
            _isReconcilingCart = false;

            if (cartChanged)
            {
                RecalculateTotals();
                RefreshCommands();
            }
        }

        if (cartChanged)
            StatusMessage = CoreResources.MsgPosCartCatalogUpdated;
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
        _isDrinkCatalogLoaded = false;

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
    // CART COMMAND AVAILABILITY
    // ==========================================

    private bool CanAddToCart(object? parameter)
    {
        if (!CanOperate ||
            parameter is not Drink drink ||
            drink.Id <= 0)
        {
            return false;
        }

        bool isAvailable = AvailableDrinks.Any(
            item => item.Id == drink.Id &&
                    item.IsActive);

        if (!isAvailable)
            return false;

        CartItem? existingItem = CartItems.FirstOrDefault(
            item => item.Drink.Id == drink.Id);

        return existingItem is null ||
               existingItem.Quantity < int.MaxValue;
    }

    private bool CanModifyCartItem(object? parameter)
    {
        return CanOperate &&
               parameter is CartItem item &&
               CartItems.Contains(item);
    }

    private bool CanIncreaseQuantity(object? parameter)
    {
        return CanModifyCartItem(parameter) &&
               parameter is CartItem item &&
               item.Quantity < int.MaxValue &&
               AvailableDrinks.Any(
                   drink => drink.Id == item.Drink.Id &&
                            drink.IsActive);
    }

    // ==========================================
    // CART OPERATIONS
    // ==========================================

    private void AddToCart(object? parameter)
    {
        if (!CanAddToCart(parameter) ||
            parameter is not Drink drink)
        {
            return;
        }

        // Use the drink from the currently loaded catalog.

        Drink availableDrink = AvailableDrinks.First(
            item => item.Id == drink.Id &&
                    item.IsActive);

        CartItem? existingItem = CartItems.FirstOrDefault(
            item => item.Drink.Id == availableDrink.Id);

        if (existingItem is null)
        {
            CartItems.Add(new CartItem(availableDrink));

            return;
        }

        ReplaceCartItem(
            existingItem,
            existingItem.Quantity + 1);
    }

    private void IncreaseQuantity(object? parameter)
    {
        if (!CanIncreaseQuantity(parameter) ||
            parameter is not CartItem item)
        {
            return;
        }

        ReplaceCartItem(
            item,
            item.Quantity + 1);
    }

    private void DecreaseQuantity(object? parameter)
    {
        if (!CanModifyCartItem(parameter) ||
            parameter is not CartItem item)
        {
            return;
        }

        // Remove the line when its quantity reaches zero.

        if (item.Quantity == 1)
        {
            CartItems.Remove(item);

            return;
        }

        ReplaceCartItem(
            item,
            item.Quantity - 1);
    }

    private void RemoveFromCart(object? parameter)
    {
        if (!CanModifyCartItem(parameter) ||
            parameter is not CartItem item)
        {
            return;
        }

        CartItems.Remove(item);
    }

    private void ClearCart()
    {
        if (!CanOperate)
            return;

        ResetCartState();
    }

    private void ReplaceCartItem(
        CartItem item,
        int quantity)
    {
        int index = CartItems.IndexOf(item);

        if (index < 0 || quantity <= 0)
            return;

        // Replace the item to notify WPF bindings.

        CartItems[index] = new CartItem(
            item.Drink,
            quantity);
    }

    private void ResetCartState()
    {
        CartItems.Clear();
    }

    // ==========================================
    // BONUS AND TOTAL CALCULATIONS
    // ==========================================

    private void RecalculateTotals()
    {
        decimal subtotal = Subtotal;

        bool loyaltyEligible =
            HasActiveCard &&
            _bonusService.CanUseBonuses(
                SelectedCustomer,
                SelectedCard).IsSuccess;

        // Determine the allowed redemption amount through Core.

        MaxRedeemableBonuses = loyaltyEligible
            ? Math.Max(
                0,
                _bonusService.CalculateMaxRedeemableBonuses(
                    subtotal,
                    AvailableBonuses))
            : 0;

        // Reset redemption if it is no longer available.

        if (!loyaltyEligible ||
            !HasCartItems ||
            MaxRedeemableBonuses == 0)
        {
            ResetBonusRedemption();
        }

        // Recalculate the requested points when the cart changes.

        if (UseBonuses)
        {
            int adjustedPoints = Math.Clamp(
                PointsToRedeem,
                0,
                MaxRedeemableBonuses);

            SetProperty(
                ref _pointsToRedeem,
                adjustedPoints,
                nameof(PointsToRedeem));
        }
        else
        {
            SetProperty(
                ref _pointsToRedeem,
                0,
                nameof(PointsToRedeem));
        }

        int pointsToSpend =
            UseBonuses ? PointsToRedeem : 0;

        // Core remains authoritative for redemption validation.

        if (pointsToSpend > 0)
        {
            var validationResult =
                _bonusService.ValidateBonusRedemption(
                    SelectedCustomer,
                    SelectedCard,
                    pointsToSpend,
                    subtotal);

            if (validationResult.IsFailure)
            {
                ResetBonusRedemption();

                pointsToSpend = 0;

                ErrorMessage =
                    validationResult.ErrorMessage
                    ?? CoreResources.BonusRedemptionInvalid;
            }
        }

        // Financial calculations are delegated to Core.

        FinalTotal =
            _bonusService.CalculateFinalAmount(
                subtotal,
                pointsToSpend);

        // Derive the displayed discount from calculated totals.

        BonusDiscount = subtotal - FinalTotal;

        // Match the current PurchaseService loyalty calculation.

        EstimatedBonusPoints = loyaltyEligible && HasCartItems
            ? _bonusService.CalculateEarnedBonuses(
                FinalTotal,
                null)
            : 0;

        OnPropertyChanged(nameof(CanRedeemBonuses));
    }

    private void ResetBonusRedemption()
    {
        SetProperty(
            ref _useBonuses,
            false,
            nameof(UseBonuses));

        SetProperty(
            ref _pointsToRedeem,
            0,
            nameof(PointsToRedeem));
    }

    // ==========================================
    // CHECKOUT
    // ==========================================

    private async Task CheckoutAsync()
    {
        int? employeeId = EmployeeId;

        if (!IsSameEmployee(employeeId))
        {
            ReportCheckoutError(
                CoreResources.DrinkServiceAuthRequired);

            return;
        }

        if (!HasCartItems)
        {
            ReportCheckoutError(
                CoreResources.PurchaseEmptyCart);

            return;
        }

        // Rejected customers cannot participate
        // in the current purchase.

        if (HasRejectedCustomer)
        {
            ReportCheckoutError(
                CustomerLookupError
                ?? CoreResources.ErrorCustomerInactive);

            return;
        }

        PurchaseResult result;

        try
        {
            // An unrecognized or unresolved card must not silently
            // turn an intended loyalty purchase into a walk-in order.

            if ((SelectedCustomer is not null ||
                 SelectedCard is not null ||
                 !string.IsNullOrWhiteSpace(CardNumberQuery)) &&
                (!HasActiveCard ||
                 SelectedCard!.CustomerId != SelectedCustomer!.Id))
            {
                ReportCheckoutError(
                    CoreResources.ErrorCustomerInvalidInput);

                return;
            }

            if (SelectedCard is not null)
            {
                var eligibility =
                    _bonusService.CanUseBonuses(
                        SelectedCustomer,
                        SelectedCard);

                if (eligibility.IsFailure)
                {
                    ReportCheckoutError(
                        eligibility.ErrorMessage
                        ?? CoreResources.ErrorCustomerInactive);

                    return;
                }
            }

            int pointsToSpend =
                UseBonuses ? PointsToRedeem : 0;

            if (pointsToSpend > 0)
            {
                var validation =
                    _bonusService.ValidateBonusRedemption(
                        SelectedCustomer,
                        SelectedCard,
                        pointsToSpend,
                        Subtotal);

                if (validation.IsFailure)
                {
                    ReportCheckoutError(
                        validation.ErrorMessage
                        ?? CoreResources.BonusRedemptionInvalid);

                    return;
                }
            }

            // Snapshot cart lines before awaiting the Core transaction.

            var items = CartItems
                .Select(item =>
                    new CartItem(
                        item.Drink,
                        item.Quantity))
                .ToArray();

            var request = new PurchaseRequest(
                employeeId: employeeId!.Value,
                items: items,
                bonusesToSpend: pointsToSpend,
                cardId: SelectedCard?.Id);

            result = await _purchaseService.ProcessPurchaseAsync(
                request);
        }
        catch (Exception exception)
        {
            Trace.TraceError(
                "POS checkout failed: {0}",
                exception.GetType().Name);

            if (IsSameEmployee(employeeId))
            {
                ReportCheckoutError(
                    CoreResources.ErrorPurchaseProcessingFailed);
            }

            return;
        }

        if (result is null || result.IsFailure)
        {
            if (IsSameEmployee(employeeId))
            {
                ReportCheckoutError(
                    result?.ErrorMessage
                    ?? CoreResources.ErrorPurchaseProcessingFailed);
            }

            // Never clear the order on a rejected or failed purchase.

            return;
        }

        // A successful Core result means the transaction is committed.
        // Consume the active order before opening a receipt dialog.
        // Closing the dialog must never allow the same order
        // to be sold again.

        LastPurchaseResult = result;

        StatusMessage = CoreResources.MsgPurchaseCompleted;

        try
        {
            ResetBonusRedemption();

            ResetCartState();

            ResetCustomerState();

            if (!IsSameEmployee(employeeId))
                return;

            // Do not display malformed confirmation data.

            if (result.PurchaseId <= 0 ||
                result.Items is null ||
                result.Items.Count == 0)
            {
                Trace.TraceError(
                    "Committed purchase returned unusable receipt data.");

                ErrorMessage = CoreResources.StatusError;

                return;
            }

            _showPurchaseConfirmation(result);
        }
        catch (Exception exception)
        {
            // Receipt/UI errors are not transaction failures.
            // Keep the committed result; do not retry persistence.

            Trace.TraceError(
                "Purchase confirmation failed: {0}",
                exception.GetType().Name);

            StatusMessage = CoreResources.MsgPurchaseCompleted;

            ErrorMessage = CoreResources.StatusError;
        }
    }

    private void ReportCheckoutError(string message)
    {
        ErrorMessage = message;

        try
        {
            _showCheckoutError(message);
        }
        catch (Exception exception)
        {
            // Preserve the original checkout error
            // if presentation fails.

            Trace.TraceError(
                "Checkout error presentation failed: {0}",
                exception.GetType().Name);
        }
    }

    // ==========================================
    // CUSTOMER LOOKUP
    // ==========================================

    private async Task FindCustomerAsync()
    {
        bool refreshRequired = _requiresCustomerRefresh;
        int? employeeId = EmployeeId;
        ClearSelectedCustomer();

        try
        {
            if (!int.TryParse(
                    CardNumberQuery.Trim(),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int cardId) ||
                cardId <= 0)
            {
                ReportCustomerLookupError(
                    CoreResources.ErrorCustomerInvalidInput);

                return;
            }

            await LoadCustomerByCardAsync(cardId);
        }
        finally
        {
            if (refreshRequired && IsSameEmployee(employeeId) &&
                !HasFoundCustomer && !string.IsNullOrWhiteSpace(CardNumberQuery))
                _requiresCustomerRefresh = true;

            RefreshCommands();
        }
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
            ReportCustomerLookupError(
                customerResult.ErrorMessage
                ?? CoreResources.CustomerNotFound);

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
            ReportCustomerLookupError(
                cardsResult.ErrorMessage
                ?? CoreResources.ErrorCustomerOperationFailed);

            return;
        }

        // Exact card number and ownership validation.

        LoyaltyCard? card = cardsResult.Value.FirstOrDefault(
            item => item.Id == cardId &&
                    item.CustomerId == customer.Id);

        if (card is null)
        {
            ReportCustomerLookupError(
                CoreResources.CardNotFound);

            return;
        }

        // A missing label must not reject an otherwise valid card.
        var lookup = await _customerService.GetCategoryNamesAsync();
        if (!IsSameEmployee(employeeId))
            return;

        CategoryNames = lookup.Value;

        // Display the actual customer and loyalty card.
        // Display does not imply purchase authorization.

        SetFoundCustomer(customer, card);

        // Core remains responsible for loyalty eligibility.

        var eligibilityResult =
            _bonusService.CanUseBonuses(customer, card);

        if (eligibilityResult.IsFailure)
        {
            // Keep the found customer visible,
            // but do not associate the card with the purchase.

            ReportCustomerLookupError(
                eligibilityResult.ErrorMessage
                ?? CoreResources.ErrorCustomerInactive);

            return;
        }

        // Only eligible customers and cards may participate
        // in the current purchase.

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

        StatusMessage = CoreResources.MsgSavedSuccessfully;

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
        _requiresCustomerRefresh = false;
        ResetBonusRedemption();

        // Remove the actual purchase association.

        SelectedCard = null;
        SelectedCustomer = null;

        // Remove display-only lookup information.

        SetFoundCustomer(null, null);
        CategoryNames = null;

        CustomerLookupError = null;

        RecalculateTotals();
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
            _requiresCatalogRefresh = false;

            ResetCartState();

            LastPurchaseResult = null;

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
        OnPropertyChanged(nameof(CanRedeemBonuses));
        OnPropertyChanged(nameof(CanCheckout));

        FindCustomerCommand.RaiseCanExecuteChanged();
        ClearCustomerCommand.RaiseCanExecuteChanged();
        AddCustomerCommand.RaiseCanExecuteChanged();

        LoadDrinksCommand.RaiseCanExecuteChanged();
        FilterDrinksCommand.RaiseCanExecuteChanged();

        AddToCartCommand.RaiseCanExecuteChanged();
        IncreaseQuantityCommand.RaiseCanExecuteChanged();
        DecreaseQuantityCommand.RaiseCanExecuteChanged();
        RemoveFromCartCommand.RaiseCanExecuteChanged();
        ClearCartCommand.RaiseCanExecuteChanged();
        RedeemMaxBonusesCommand.RaiseCanExecuteChanged();
        CheckoutCommand.RaiseCanExecuteChanged();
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

                ResetCartState();

                LastPurchaseResult = null;

                StatusMessage = null;
                ErrorMessage = null;
            }

            IsBusy = false;

            RefreshPermissions();
        }
    }
}