using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Commands;
using CoffeeLoyalty.WPF.Helpers;

namespace CoffeeLoyalty.WPF.ViewModels;

public sealed class CustomersViewModel : ViewModelBase
{
    private readonly ICustomerService _customers;
    private readonly IAuthService _auth;
    private readonly ICustomerDialogService _dialogs;
    private string _searchQuery = string.Empty;
    private Customer? _selectedCustomer;
    private IReadOnlyDictionary<int, string>? _categoryNames;
    private LoyaltyCard? _selectedCard;
    private string? _statusMessage;
    private string? _errorMessage;
    private bool _isBusy;

    private static readonly TimeSpan LiveSearchDelay =
        TimeSpan.FromMilliseconds(250);

    private CancellationTokenSource? _pendingSearch;
    private TaskCompletionSource<bool>? _operationCompleted;
    private bool _isViewActive;
    private bool _restoringCustomerSelection;
    private bool _cardsPaused;
    private long _cardsRequestVersion;
    private bool _isCardsLoading;
    private bool _areCardsLoaded;
    private string? _cardsErrorMessage;

    // Wait for the latest selection's automatic card request in tests or hosts.
    public Task PendingCardsTask { get; private set; } = Task.CompletedTask;

    // Exposes completion of the latest scheduled search without blocking the UI.
    public Task PendingSearchTask { get; private set; } = Task.CompletedTask;

    public CustomersViewModel(
        ICustomerService customers,
        IAuthService auth,
        ICustomerDialogService dialogs)
    {
        _customers = customers ?? throw new ArgumentNullException(nameof(customers));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        SearchCommand = new AsyncRelayCommand(
            _ => ExecuteSearchAsync(),
            _ => CanRead);
        LoadCardsCommand = new AsyncRelayCommand(
            _ => StartCardsLoad(SelectedCard?.Id),
            _ => CanRead && !IsCardsLoading && SelectedCustomer is not null);
        AddCustomerCommand = new AsyncRelayCommand(
            _ => RunAsync(AddCustomerAsync),
            _ => CanRead);
        EditCustomerCommand = new AsyncRelayCommand(
            _ => RunAsync(EditCustomerAsync),
            _ => CanEditCustomer);
        DeactivateCustomerCommand = new AsyncRelayCommand(
            _ => RunAsync(() => SetCustomerActiveAsync(false)),
            _ => CanDeactivateCustomer);
        ActivateCustomerCommand = new AsyncRelayCommand(
            _ => RunAsync(() => SetCustomerActiveAsync(true)),
            _ => CanActivateCustomer);
        IssueCardCommand = new AsyncRelayCommand(
            _ => RunAsync(IssueCardAsync),
            _ => CanIssueCard);
        BlockCardCommand = new AsyncRelayCommand(
            _ => RunAsync(() => SetCardActiveAsync(false)),
            _ => CanBlockCard);
        ActivateCardCommand = new AsyncRelayCommand(
            _ => RunAsync(() => SetCardActiveAsync(true)),
            _ => CanActivateCard);
    }

    public ObservableCollection<Customer> Customers { get; } = new();
    public ObservableCollection<LoyaltyCard> SelectedCustomerCards { get; } = new();

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand LoadCardsCommand { get; }
    public AsyncRelayCommand AddCustomerCommand { get; }
    public AsyncRelayCommand EditCustomerCommand { get; }
    public AsyncRelayCommand DeactivateCustomerCommand { get; }
    public AsyncRelayCommand ActivateCustomerCommand { get; }
    public AsyncRelayCommand IssueCardCommand { get; }
    public AsyncRelayCommand BlockCardCommand { get; }
    public AsyncRelayCommand ActivateCardCommand { get; }

    // Only committed changes invalidate the POS customer snapshot.
    public event EventHandler? CustomerChanged;

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value ?? string.Empty))
            {
                ScheduleLiveSearch();
                SearchCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public IReadOnlyDictionary<int, string>? CategoryNames
    {
        get => _categoryNames;
        private set => SetProperty(ref _categoryNames, value);
    }

    public Customer? SelectedCustomer
    {
        get => _selectedCustomer;
        set
        {
            // Accept only a row from the current list.
            if (value is not null && !Customers.Contains(value))
                return;

            if (SetProperty(ref _selectedCustomer, value))
            {
                if (value is not null && !_restoringCustomerSelection)
                    _ = StartCardsLoad();
                else
                    ResetCardsState();

                RefreshCommands();
            }
        }
    }

    public LoyaltyCard? SelectedCard
    {
        get => _selectedCard;
        set
        {
            // Accept only a loaded card belonging to the currently selected customer.
            if (value is not null &&
                (SelectedCustomer is null ||
                 value.CustomerId != SelectedCustomer.Id ||
                 !SelectedCustomerCards.Contains(value)))
                return;

            if (SetProperty(ref _selectedCard, value))
                RefreshCommands();
        }
    }

    public bool IsManager => _auth.HasPermission(UserRole.Manager);
    public bool CanEditCustomer => !IsBusy && !IsCardsLoading && IsManager && SelectedCustomer is not null;
    public bool CanDeactivateCustomer => CanEditCustomer && SelectedCustomer?.IsActive == true;
    public bool CanActivateCustomer => CanEditCustomer && SelectedCustomer?.IsActive == false;
    public bool CanIssueCard => CanEditCustomer && SelectedCustomer?.IsActive == true;
    public bool CanChangeCardStatus => _auth.HasPermission(UserRole.Cashier);
    private bool CanManageSelectedCard => CanRead && !IsCardsLoading && SelectedCustomer is not null &&
        SelectedCard is not null &&
        SelectedCard.CustomerId == SelectedCustomer?.Id &&
        SelectedCustomerCards.Contains(SelectedCard);
    public bool CanBlockCard => CanManageSelectedCard && SelectedCard?.IsActive == true;
    public bool CanActivateCard => CanManageSelectedCard && SelectedCard?.IsActive == false;
    private bool CanRead => !IsBusy && _auth.HasPermission(UserRole.Cashier);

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
        private set => SetProperty(ref _statusMessage, value);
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

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool IsCardsLoading
    {
        get => _isCardsLoading;
        private set
        {
            if (SetProperty(ref _isCardsLoading, value))
                RefreshCommands();
        }
    }

    public bool AreCardsLoaded
    {
        get => _areCardsLoaded;
        private set
        {
            if (SetProperty(ref _areCardsLoaded, value))
                OnPropertyChanged(nameof(ShowEmptyCards));
        }
    }

    public bool ShowEmptyCards => AreCardsLoaded && SelectedCustomerCards.Count == 0;

    public string? CardsErrorMessage
    {
        get => _cardsErrorMessage;
        private set
        {
            if (SetProperty(ref _cardsErrorMessage, value))
                OnPropertyChanged(nameof(HasCardsError));
        }
    }

    public bool HasCardsError => !string.IsNullOrEmpty(CardsErrorMessage);

    // The host can call this when opening the view or changing the employee session.
    public Task LoadAsync() => SearchCommand.ExecuteAsync();

    // A view that is no longer visible must not start a delayed search
    // while an employee is working in another application section.
    public void PauseLiveSearch()
    {
        _isViewActive = false;
        _cardsPaused = true;
        CancelPendingSearch();
        // Keep the selected account for reopening, but invalidate any pending card result.
        ResetCardsState();
    }

    public void ResumeLiveSearch()
    {
        if (_isViewActive ||
            !_auth.HasPermission(UserRole.Cashier) ||
            _auth.CurrentEmployee is null)
            return;

        _isViewActive = true;
        CategoryNames = null;
        _cardsPaused = false;

        // Refresh on every section activation, including the first one.
        // An empty query loads all customers; a non-empty query stays active.
        // Reuse a search already scheduled by the query binding.
        if (_pendingSearch is null)
            ScheduleLiveSearch();
    }

    private Task ExecuteSearchAsync()
    {
        // Clicking Search or pressing Enter bypasses the debounce.
        CancelPendingSearch();
        return RunAsync(() => ReloadCustomersAsync(SelectedCustomer?.Id, SelectedCard?.Id));
    }

    private void ScheduleLiveSearch()
    {
        CancelPendingSearch();

        int? employeeId = _auth.CurrentEmployee?.Id;
        if (!_auth.HasPermission(UserRole.Cashier) || employeeId is null)
            return;

        var cancellation = new CancellationTokenSource();
        _pendingSearch = cancellation;
        PendingSearchTask = RunDebouncedSearchAsync(cancellation, employeeId.Value);
    }

    private async Task RunDebouncedSearchAsync(
        CancellationTokenSource cancellation,
        int employeeId)
    {
        var token = cancellation.Token;

        try
        {
            await Task.Delay(LiveSearchDelay, token);

            // Never run parallel Core calls from this ViewModel.
            // If another operation is still running, wait without blocking typing.
            while (_operationCompleted is { } operation)
                await operation.Task.WaitAsync(token);

            token.ThrowIfCancellationRequested();

            if (!ReferenceEquals(_pendingSearch, cancellation) ||
                !IsSameEmployee(employeeId))
                return;

            // The Core call is deliberately not cancelled once it starts.
            // A newer query waits and the old result is ignored if outdated.
            _pendingSearch = null;
            await RunAsync(() => ReloadCustomersAsync(SelectedCustomer?.Id, SelectedCard?.Id));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Expected when typing continues, the view closes or logout occurs.
        }
        finally
        {
            if (ReferenceEquals(_pendingSearch, cancellation))
                _pendingSearch = null;

            cancellation.Dispose();
        }
    }

    private void CancelPendingSearch()
    {
        var cancellation = _pendingSearch;
        _pendingSearch = null;
        cancellation?.Cancel();
    }

    private bool IsSameEmployee(int? employeeId)
    {
        return employeeId.HasValue &&
               _auth.HasPermission(UserRole.Cashier) &&
               _auth.CurrentEmployee?.Id == employeeId;
    }

    public void RefreshPermissions()
    {
        if (!_auth.HasPermission(UserRole.Cashier))
        {
            CancelPendingSearch();
            _isViewActive = false;
            CategoryNames = null;
            SetProperty(ref _searchQuery, string.Empty, nameof(SearchQuery));
            ClearCustomers();
            StatusMessage = null;
            ErrorMessage = null;
        }

        RefreshCommands();
    }

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(IsManager));
        OnPropertyChanged(nameof(CanChangeCardStatus));
        OnPropertyChanged(nameof(CanEditCustomer));
        OnPropertyChanged(nameof(CanDeactivateCustomer));
        OnPropertyChanged(nameof(CanActivateCustomer));
        OnPropertyChanged(nameof(CanIssueCard));
        OnPropertyChanged(nameof(CanBlockCard));
        OnPropertyChanged(nameof(CanActivateCard));
        SearchCommand.RaiseCanExecuteChanged();
        LoadCardsCommand.RaiseCanExecuteChanged();
        AddCustomerCommand.RaiseCanExecuteChanged();
        EditCustomerCommand.RaiseCanExecuteChanged();
        DeactivateCustomerCommand.RaiseCanExecuteChanged();
        ActivateCustomerCommand.RaiseCanExecuteChanged();
        IssueCardCommand.RaiseCanExecuteChanged();
        BlockCardCommand.RaiseCanExecuteChanged();
        ActivateCardCommand.RaiseCanExecuteChanged();
    }

    // One busy state prevents overlapping searches, writes and modal dialogs.
    private async Task RunAsync(Func<Task> action, bool clearFeedback = true)
    {
        if (!CanRead)
            return;

        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _operationCompleted = completion;

        IsBusy = true;
        if (clearFeedback)
        {
            StatusMessage = null;
            ErrorMessage = null;
        }
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            // Never display raw technical exception messages to the employee.
            Trace.TraceError("Customer presentation operation failed: {0}", exception.GetType().Name);
            ErrorMessage = CoreResources.ErrorCustomerOperationFailed;
        }
        finally
        {
            try
            {
                IsBusy = false;
                if (!_auth.HasPermission(UserRole.Cashier))
                    RefreshPermissions();
            }
            finally
            {
                if (ReferenceEquals(_operationCompleted, completion))
                    _operationCompleted = null;

                completion.TrySetResult(true);
            }
        }
    }

    // An empty query loads all accounts, including inactive accounts.
    private async Task ReloadCustomersAsync(int? preferredId, int? preferredCardId = null)
    {
        string query = SearchQuery.Trim();
        int? employeeId = _auth.CurrentEmployee?.Id;
        var result = query.Length == 0
            ? await _customers.GetAllCustomersAsync()
            : await _customers.SearchCustomersAsync(query);

        // Both the customer read and the name lookup can finish after a new query or logout.
        bool IsCurrent() => IsSameEmployee(employeeId) &&
            string.Equals(query, SearchQuery.Trim(), StringComparison.Ordinal);

        if (!IsCurrent())
            return;

        if (!Succeeded(result))
        {
            ClearCustomers();
            return;
        }

        // Reuse the current lookup while filtering. Refresh on a full load or a new category.
        var rows = result.Value!;
        var names = CategoryNames;
        if (rows.Count > 0 && (query.Length == 0 || names is null ||
            rows.Any(row => !names.ContainsKey(row.CategoryId))))
        {
            var lookup = await _customers.GetCategoryNamesAsync();
            if (!IsCurrent())
                return;

            CategoryNames = lookup.Value;
        }

        // The enclosing search or save already holds the operation gate. Restore the
        // selected row without scheduling a second operation, then load its cards once.
        _restoringCustomerSelection = true;
        try
        {
            ClearCustomers();
            foreach (var customer in rows)
                Customers.Add(customer);

            SelectedCustomer = Customers.FirstOrDefault(customer => customer.Id == preferredId);
        }
        finally
        {
            _restoringCustomerSelection = false;
        }

        if (SelectedCustomer is not null)
            await StartCardsLoad(preferredCardId, insideOperation: true);

        if (Customers.Count == 0 && StatusMessage is null)
            StatusMessage = CoreResources.MsgNoResults;
    }

    private void ClearCustomers()
    {
        if (SelectedCustomer is not null)
            SelectedCustomer = null;
        else
            ResetCardsState();

        Customers.Clear();
    }

    private void ResetCardsState()
    {
        // A new selection (even A -> B -> A), view dismissal or logout invalidates old results.
        _cardsRequestVersion++;
        AreCardsLoaded = false;
        CardsErrorMessage = null;
        SelectedCard = null;
        SelectedCustomerCards.Clear();
        IsCardsLoading = false;
    }

    private Task StartCardsLoad(int? preferredCardId = null, bool insideOperation = false)
    {
        ResetCardsState();
        var selected = SelectedCustomer;
        int? employeeId = _auth.CurrentEmployee?.Id;
        if (_cardsPaused || selected is null || !IsSameEmployee(employeeId))
            return Task.CompletedTask;

        long version = _cardsRequestVersion;
        IsCardsLoading = true;
        PendingCardsTask = RunCardsLoadAsync(selected, employeeId!.Value, version,
            preferredCardId, insideOperation);
        return PendingCardsTask;
    }

    private bool IsCurrentCardsRequest(Customer selected, int employeeId, long version) =>
        !_cardsPaused &&
        version == _cardsRequestVersion &&
        ReferenceEquals(selected, SelectedCustomer) &&
        IsSameEmployee(employeeId);

    private async Task RunCardsLoadAsync(Customer selected, int employeeId, long version,
        int? preferredCardId, bool insideOperation)
    {
        try
        {
            if (!insideOperation)
            {
                // Core operations remain serialized. Coalesce obsolete queued selections:
                // only the latest request may run once the current operation finishes.
                while (_operationCompleted is { } operation)
                {
                    await operation.Task;
                    if (!IsCurrentCardsRequest(selected, employeeId, version))
                        return;
                }
            }

            if (!IsCurrentCardsRequest(selected, employeeId, version))
                return;

            if (insideOperation)
                await ReadCardsAsync(selected, employeeId, version, preferredCardId);
            else
                await RunAsync(() => ReadCardsAsync(selected, employeeId, version, preferredCardId),
                    clearFeedback: false);
        }
        finally
        {
            if (version == _cardsRequestVersion)
                IsCardsLoading = false;
        }
    }

    private async Task ReadCardsAsync(Customer selected, int employeeId, long version, int? preferredCardId)
    {
        try
        {
            // Read only the chosen customer's real card records, not all customers' cards.
            var result = await _customers.GetCustomerCardsAsync(selected.Id);

            if (!IsCurrentCardsRequest(selected, employeeId, version))
                return;

            if (result.IsFailure)
            {
                CardsErrorMessage = CustomerErrorMessage(result);
                return;
            }

            foreach (var card in result.Value!)
            {
                if (card.CustomerId == selected.Id)
                    SelectedCustomerCards.Add(card);
            }

            SelectedCard = SelectedCustomerCards.FirstOrDefault(card => card.Id == preferredCardId);
            AreCardsLoaded = true;
        }
        catch (Exception exception)
        {
            // Keep card-read errors local to this panel and never expose technical details.
            Trace.TraceError("Customer card load failed: {0}", exception.GetType().Name);
            if (IsCurrentCardsRequest(selected, employeeId, version))
            {
                SelectedCard = null;
                SelectedCustomerCards.Clear();
                CardsErrorMessage = CoreResources.ErrorCustomerOperationFailed;
            }
        }
    }

    private async Task AddCustomerAsync()
    {
        var input = _dialogs.ShowEditor(null);
        if (input is null || !ValidateInput(input))
            return;

        // Core assigns the default category and creates the first card atomically.
        var result = await _customers.RegisterCustomerAsync(
            input.CustomerName.Trim(), input.BirthDate);

        if (Succeeded(result))
            await RefreshAfterSaveAsync(result.Value!.CustomerId, result.Value!.Id);
    }

    private async Task EditCustomerAsync()
    {
        var selected = SelectedCustomer;
        if (!IsManager || selected is null)
            return;

        var input = _dialogs.ShowEditor(new CustomerInput(
            selected.CustomerName, selected.BirthDate));

        if (input is null || !ValidateInput(input))
            return;

        // Send a separate model instance. Cancelled or failed edits leave the row unchanged.
        var updated = new Customer(
            selected.CategoryId, input.CustomerName.Trim(), selected.BonusBalance,
            input.BirthDate, selected.IsActive, selected.TimeStamp)
        {
            Id = selected.Id
        };

        // Core updates only personal details, preserving balances/category/status.
        var result = await _customers.UpdateCustomerAsync(updated);
        if (Succeeded(result))
            await RefreshAfterSaveAsync(selected.Id, SelectedCard?.Id);
    }

    private async Task SetCustomerActiveAsync(bool isActive)
    {
        var selected = SelectedCustomer;
        if (!IsManager || selected is null || selected.IsActive == isActive)
            return;

        int? preferredCardId = SelectedCard?.Id;
        string message = isActive
            ? CoreResources.DlgConfirmActivateCustomer
            : CoreResources.DlgConfirmDeactivateCustomer;

        if (!_dialogs.Confirm(message, CoreResources.TitleConfirmation) || !IsManager)
            return;

        // Account status is independent of every individual card status.
        var result = await _customers.SetCustomerActiveStatusAsync(selected.Id, isActive);
        if (Succeeded(result))
            await RefreshAfterSaveAsync(selected.Id, preferredCardId);
    }

    private async Task IssueCardAsync()
    {
        var selected = SelectedCustomer;
        if (!IsManager || selected?.IsActive != true)
            return;

        if (!_dialogs.Confirm(CoreResources.DlgConfirmIssueCard, CoreResources.TitleConfirmation) || !IsManager)
            return;

        // Core assigns the new card number and checks that the account is active.
        var result = await _customers.IssueCardAsync(selected.Id);
        if (Succeeded(result))
            await RefreshAfterSaveAsync(selected.Id, result.Value!.Id);
    }

    private async Task SetCardActiveAsync(bool isActive)
    {
        var customer = SelectedCustomer;
        var card = SelectedCard;
        if (!CanChangeCardStatus || customer is null || card is null ||
            card.CustomerId != customer.Id || !SelectedCustomerCards.Contains(card) ||
            card.IsActive == isActive)
            return;

        string message = isActive
            ? CoreResources.DlgConfirmActivateCard
            : CoreResources.DlgConfirmBlockCard;

        if (!_dialogs.Confirm(message, CoreResources.TitleConfirmation) || !CanChangeCardStatus ||
            !ReferenceEquals(customer, SelectedCustomer) || !ReferenceEquals(card, SelectedCard))
            return;

        // Only this card changes; other cards and the customer account remain unchanged.
        var result = await _customers.SetCardActiveStatusAsync(card.Id, isActive);
        if (Succeeded(result))
            await RefreshAfterSaveAsync(customer.Id, card.Id);
    }

    private async Task RefreshAfterSaveAsync(int customerId, int? preferredCardId = null)
    {
        // Publish the committed write even if the subsequent list refresh fails.
        StatusMessage = CoreResources.MsgSavedSuccessfully;
        CustomerChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await ReloadCustomersAsync(customerId, preferredCardId);
        }
        catch
        {
            ClearCustomers();
            throw;
        }
    }

    private bool ValidateInput(CustomerInput input)
    {
        if (string.IsNullOrWhiteSpace(input.CustomerName))
            ErrorMessage = CoreResources.ValCustomerNameRequired;
        else if (input.BirthDate > DateOnly.FromDateTime(DateTime.Today))
            ErrorMessage = CoreResources.ErrorCustomerInvalidInput;
        else
            return true;

        return false;
    }

    private bool Succeeded(OperationResult result)
    {
        if (result.IsSuccess)
            return true;

        ErrorMessage = CustomerErrorMessage(result);
        return false;
    }

    private static string CustomerErrorMessage(OperationResult result) =>
        result.ErrorCode switch
        {
            "ACCESS_DENIED" => CoreResources.ErrorCustomerAccessDenied,
            "INVALID_INPUT" => CoreResources.ErrorCustomerInvalidInput,
            "NOT_FOUND" => CoreResources.ErrorCustomerNotFound,
            "CATEGORY_NOT_FOUND" => CoreResources.ErrorCustomerCategoryMissing,
            "CUSTOMER_INACTIVE" => CoreResources.ErrorCustomerInactive,
            _ => CoreResources.ErrorCustomerOperationFailed
        };
}
