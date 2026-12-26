using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;
using Moq;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class CashierViewModelTests
{
    // ==========================================
    // INITIAL STATE AND AUTHORIZATION
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public void Constructor_InitializesEmptyPosForAuthorizedEmployee(UserRole role)
    {
        var context = new TestContext(role);
        var vm = context.ViewModel;

        Assert.True(vm.IsAuthenticated);
        Assert.True(vm.CanOperate);
        Assert.Equal<int?>(42, vm.EmployeeId);
        Assert.Equal(role == UserRole.Manager, vm.IsManager);

        Assert.Empty(vm.AvailableDrinks);
        Assert.Empty(vm.CartItems);

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);
        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.False(vm.HasFoundCustomer);
        Assert.False(vm.HasRejectedCustomer);
        Assert.False(vm.HasCustomerLookupError);

        Assert.Equal(
            CoreResources.DrinkCategoryAll,
            vm.SelectedDrinkType);

        Assert.Equal(0m, vm.Subtotal);
        Assert.Equal(0m, vm.FinalTotal);

        Assert.False(vm.CheckoutCommand.CanExecute(null));
        Assert.False(vm.CanRedeemBonuses);
    }

    [Theory]
    [InlineData("customerService")]
    [InlineData("drinkService")]
    [InlineData("bonusService")]
    [InlineData("authService")]
    [InlineData("employeeContext")]
    [InlineData("customerDialogs")]
    [InlineData("purchaseService")]
    [InlineData("showPurchaseConfirmation")]
    [InlineData("showCheckoutError")]
    public void Constructor_RejectsMissingRequiredDependency(string parameter)
    {
        var context = new TestContext();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new CashierViewModel(
                parameter == "customerService" ? null! : context.Customers.Object,
                parameter == "drinkService" ? null! : context.Drinks.Object,
                parameter == "bonusService" ? null! : context.Bonuses,
                parameter == "authService" ? null! : context.Auth,
                parameter == "employeeContext" ? null! : context.Session,
                parameter == "customerDialogs" ? null! : context.Dialogs.Object,
                parameter == "purchaseService" ? null! : context.Purchases.Object,
                parameter == "showPurchaseConfirmation"
                    ? null!
                    : (Action<PurchaseResult>)(_ => { }),
                parameter == "showCheckoutError"
                    ? null!
                    : (Action<string>)(_ => { })));

        Assert.Equal(parameter, exception.ParamName);
    }

    [Fact]
    public async Task MissingSession_BlocksCatalogCustomerAndCheckoutCommands()
    {
        var context = new TestContext();

        await context.Auth.LogoutAsync();

        var vm = context.ViewModel;

        vm.CardNumberQuery = "101";

        Assert.False(vm.IsAuthenticated);
        Assert.False(vm.CanOperate);

        Assert.False(vm.LoadDrinksCommand.CanExecute(null));
        Assert.False(vm.FindCustomerCommand.CanExecute(null));
        Assert.False(vm.AddCustomerCommand.CanExecute(null));
        Assert.False(vm.CheckoutCommand.CanExecute(null));

        await vm.LoadAsync();
        await vm.FindCustomerCommand.ExecuteAsync();
        await vm.AddCustomerCommand.ExecuteAsync();
        await vm.CheckoutCommand.ExecuteAsync();

        context.Drinks.VerifyNoOtherCalls();
        context.Customers.VerifyNoOtherCalls();
        context.Dialogs.VerifyNoOtherCalls();
        context.Purchases.VerifyNoOtherCalls();

        Assert.Empty(context.Confirmations);
    }

    [Fact]
    public async Task EmptyCart_BlocksCheckout()
    {
        var context = new TestContext();

        Assert.False(
            context.ViewModel.CheckoutCommand.CanExecute(null));

        await context.ViewModel.CheckoutCommand.ExecuteAsync();

        context.Purchases.VerifyNoOtherCalls();

        Assert.Empty(context.Confirmations);
    }

    // ==========================================
    // DRINK CATALOG
    // ==========================================

    [Fact]
    public async Task LoadAsync_UsesCoreCatalogAndExcludesInactiveDrinks()
    {
        var context = new TestContext();

        var coffee = CreateDrink(
            1, "Cappuccino", 3.80m, "Coffee");

        var tea = CreateDrink(
            2, "Tea", 2.80m, "Tea");

        var inactive = CreateDrink(
            3, "Mocha", 4.50m, "Coffee", false);

        await context.LoadCatalogAsync(coffee, tea, inactive);

        Assert.Equal(
            new[] { coffee, tea },
            context.ViewModel.AvailableDrinks.ToArray());

        Assert.Equal(
            new[] { coffee, tea },
            context.ViewModel.FilteredDrinks.ToArray());

        Assert.Contains("Coffee", context.ViewModel.DrinkTypes);
        Assert.Contains("Tea", context.ViewModel.DrinkTypes);

        Assert.True(context.ViewModel.HasAvailableDrinks);

        context.Drinks.Verify(service =>
            service.GetAvailableDrinksAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task FilterDrinksCommand_UsesLoadedCatalogWithoutAdditionalRequests()
    {
        var context = new TestContext();

        var coffee = CreateDrink(
            1, "Cappuccino", 3.80m, "Coffee");

        var latte = CreateDrink(
            2, "Latte", 4.20m, "coffee");

        var tea = CreateDrink(
            3, "Tea", 2.80m, "Tea");

        await context.LoadCatalogAsync(coffee, latte, tea);

        var vm = context.ViewModel;

        vm.FilterDrinksCommand.Execute("Coffee");

        Assert.Equal(
            new[] { coffee, latte },
            vm.FilteredDrinks.ToArray());

        Assert.Equal(3, vm.AvailableDrinks.Count);

        vm.FilterDrinksCommand.Execute(
            CoreResources.DrinkCategoryAll);

        Assert.Equal(3, vm.FilteredDrinks.Count);

        context.Drinks.Verify(service =>
            service.GetAvailableDrinksAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task UnknownDrinkFilter_DoesNotChangeSelection()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(CreateDrink());

        var vm = context.ViewModel;

        Assert.False(
            vm.FilterDrinksCommand.CanExecute("Unknown"));

        vm.FilterDrinksCommand.Execute("Unknown");

        Assert.Equal(
            CoreResources.DrinkCategoryAll,
            vm.SelectedDrinkType);

        Assert.Single(vm.FilteredDrinks);
    }

    [Fact]
    public async Task ReloadCatalog_DoesNotDuplicateDrinksAndResetsMissingFilter()
    {
        var context = new TestContext();

        var coffee = CreateDrink();

        var tea = CreateDrink(
            2, "Tea", 2.80m, "Tea");

        await context.LoadCatalogAsync(coffee, tea);

        context.ViewModel.SelectedDrinkType = "Tea";

        await context.LoadCatalogAsync(coffee);

        Assert.Single(context.ViewModel.AvailableDrinks);
        Assert.Single(context.ViewModel.FilteredDrinks);

        Assert.Equal(
            CoreResources.DrinkCategoryAll,
            context.ViewModel.SelectedDrinkType);
    }

    [Fact]
    public async Task LoadCatalog_FailureClearsCatalogAndReportsError()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(CreateDrink());

        context.Drinks.Setup(service =>
                service.GetAvailableDrinksAsync(
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<IReadOnlyList<Drink>>.Failure(
                    CoreResources.DrinkUnavailable));

        await context.ViewModel.LoadAsync();

        Assert.Empty(context.ViewModel.AvailableDrinks);
        Assert.Empty(context.ViewModel.FilteredDrinks);

        Assert.True(context.ViewModel.HasError);
        Assert.True(context.ViewModel.HasGlobalError);

        Assert.Equal(
            CoreResources.DrinkUnavailable,
            context.ViewModel.ErrorMessage);

        Assert.False(context.ViewModel.IsBusy);
    }

    // ==========================================
    // CUSTOMER LOOKUP AND REGISTRATION
    // ==========================================

    [Fact]
    public async Task TierNames_BlockedCardKeepsDisplayOnlyTierUntilCardNumberChanges()
    {
        var context = new TestContext();
        var vm = context.ViewModel;
        var customer = new Customer(76, "Customer") { Id = 11 };
        context.Customers.Setup(s => s.GetCategoryNamesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyDictionary<int, string>>.Success(
                new Dictionary<int, string> { [76] = "Club" }));

        await context.SelectCustomerAsync(customer, CreateCard(customer, isActive: false));

        Assert.True(vm.HasRejectedCustomer);
        Assert.Null(vm.SelectedCustomer);
        Assert.Equal("Club", vm.CategoryNames![vm.FoundCustomer!.CategoryId]);
        Assert.False(vm.CanRedeemBonuses);
        vm.CardNumberQuery = "202";
        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.CategoryNames);
    }

    [Fact]
    public async Task TierNames_ReadFailureDoesNotRejectAnActiveCardOrChangeBonuses()
    {
        var context = new TestContext();
        var vm = context.ViewModel;
        var customer = CreateCustomer(bonusBalance: 75);
        context.Customers.Setup(s => s.GetCategoryNamesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyDictionary<int, string>>.Failure("private error"));

        await context.SelectCustomerAsync(customer, CreateCard(customer));
        await context.AddDrinkAsync();

        Assert.Same(customer, vm.SelectedCustomer);
        Assert.True(vm.HasActiveCard);
        Assert.Null(vm.CategoryNames);
        Assert.Equal(75, vm.AvailableBonuses);
        Assert.True(vm.CanCheckout);
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task FindCustomer_SelectsMatchingActiveCardAndCustomer()
    {
        var context = new TestContext();

        var customer = CreateCustomer();
        var card = CreateCard(customer);

        await context.SelectCustomerAsync(customer, card);

        var vm = context.ViewModel;

        // Customer is displayed and authorized for purchase.

        Assert.Same(customer, vm.FoundCustomer);
        Assert.Same(card, vm.FoundCard);
        Assert.True(vm.HasFoundCustomer);

        Assert.Same(customer, vm.SelectedCustomer);
        Assert.Same(card, vm.SelectedCard);

        Assert.True(vm.HasCustomer);
        Assert.True(vm.HasActiveCard);

        Assert.Equal(
            customer.BonusBalance,
            vm.AvailableBonuses);

        Assert.Equal("101", vm.CardNumberQuery);

        Assert.False(vm.HasRejectedCustomer);
        Assert.False(vm.HasCustomerLookupError);
        Assert.False(vm.HasError);
        Assert.Null(vm.CustomerLookupError);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-4")]
    [InlineData("2147483648")]
    public async Task InvalidCardNumber_ReportsErrorWithoutServiceCall(string query)
    {
        var context = new TestContext();

        var vm = context.ViewModel;

        vm.CardNumberQuery = query;

        await vm.FindCustomerCommand.ExecuteAsync();

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);
        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.False(vm.HasFoundCustomer);
        Assert.True(vm.HasCustomerLookupError);
        Assert.False(vm.HasGlobalError);

        Assert.Equal(
            CoreResources.ErrorCustomerInvalidInput,
            vm.ErrorMessage);

        Assert.Equal(
            CoreResources.ErrorCustomerInvalidInput,
            vm.CustomerLookupError);

        context.Customers.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UnknownCard_ReportsCoreErrorAndClearsPreviousSelection()
    {
        var context = new TestContext();

        var customer = CreateCustomer();

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        context.Customers.Setup(service =>
                service.GetCustomerByCardAsync(
                    999,
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<Customer>.Failure(
                    CoreResources.CardNotFound));

        var vm = context.ViewModel;

        vm.CardNumberQuery = "999";

        await vm.FindCustomerCommand.ExecuteAsync();

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);

        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.False(vm.HasFoundCustomer);
        Assert.False(vm.HasActiveCard);
        Assert.True(vm.HasCustomerLookupError);
        Assert.False(vm.HasGlobalError);

        Assert.Equal(
            CoreResources.CardNotFound,
            vm.ErrorMessage);

        Assert.Equal(
            CoreResources.CardNotFound,
            vm.CustomerLookupError);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task InactiveCustomerOrCard_IsNotSelected(
        bool customerActive,
        bool cardActive)
    {
        var context = new TestContext();

        var customer = CreateCustomer(
            isActive: customerActive);

        var card = CreateCard(
            customer,
            isActive: cardActive);

        await context.SelectCustomerAsync(customer, card);

        var vm = context.ViewModel;

        // Rejected customer and card remain visible.

        Assert.Same(customer, vm.FoundCustomer);
        Assert.Same(card, vm.FoundCard);
        Assert.True(vm.HasFoundCustomer);

        // Display does not imply purchase authorization.

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);

        Assert.False(vm.HasCustomer);
        Assert.False(vm.HasActiveCard);

        // Lookup errors belong to CustomerPanel.

        Assert.True(vm.HasRejectedCustomer);
        Assert.True(vm.HasCustomerLookupError);
        Assert.True(vm.HasError);
        Assert.False(vm.HasGlobalError);

        Assert.Equal(
            vm.ErrorMessage,
            vm.CustomerLookupError);

        // Rejected cards cannot redeem or earn bonuses.

        Assert.False(vm.CanRedeemBonuses);
        Assert.Equal(0, vm.AvailableBonuses);
        Assert.Equal(0, vm.EstimatedBonusPoints);

        // The cart remains usable, but checkout is blocked.

        await context.AddDrinkAsync();

        Assert.Single(vm.CartItems);
        Assert.True(vm.HasRejectedCustomer);
        Assert.True(vm.HasCustomerLookupError);

        Assert.False(vm.CanRedeemBonuses);
        Assert.Equal(0, vm.EstimatedBonusPoints);

        Assert.False(vm.CheckoutCommand.CanExecute(null));

        await vm.CheckoutCommand.ExecuteAsync();

        context.Purchases.VerifyNoOtherCalls();

        Assert.Empty(context.Confirmations);

        // Clearing the rejected card allows a walk-in purchase.

        vm.ClearCustomerCommand.Execute(null);

        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);
        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);

        Assert.False(vm.HasRejectedCustomer);
        Assert.False(vm.HasCustomerLookupError);
        Assert.Empty(vm.CardNumberQuery);

        Assert.Single(vm.CartItems);

        Assert.True(vm.CheckoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChangingCardNumber_ClearsRejectedLookup()
    {
        var context = new TestContext();

        var customer = CreateCustomer();

        var card = CreateCard(
            customer,
            isActive: false);

        await context.SelectCustomerAsync(customer, card);

        var vm = context.ViewModel;

        Assert.True(vm.HasFoundCustomer);
        Assert.True(vm.HasRejectedCustomer);
        Assert.True(vm.HasCustomerLookupError);

        // Change the requested loyalty card number.

        vm.CardNumberQuery = "102";

        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);

        Assert.False(vm.HasFoundCustomer);
        Assert.False(vm.HasRejectedCustomer);
        Assert.False(vm.HasCustomerLookupError);
        Assert.False(vm.HasError);
        Assert.False(vm.HasGlobalError);

        Assert.Null(vm.CustomerLookupError);

        Assert.False(vm.UseBonuses);
        Assert.Equal(0, vm.PointsToRedeem);
    }

    [Fact]
    public async Task Lookup_RejectsCardThatDoesNotMatchRequestedNumber()
    {
        var context = new TestContext();

        var customer = CreateCustomer();

        var otherCard = CreateCard(
            customer,
            id: 102);

        context.Customers.Setup(service =>
                service.GetCustomerByCardAsync(
                    101,
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<Customer>.Success(customer));

        context.Customers.Setup(service =>
                service.GetCustomerCardsAsync(
                    customer.Id,
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<IReadOnlyList<LoyaltyCard>>.Success(
                    new[] { otherCard }));

        var vm = context.ViewModel;

        vm.CardNumberQuery = "101";

        await vm.FindCustomerCommand.ExecuteAsync();

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);
        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.False(vm.HasFoundCustomer);
        Assert.True(vm.HasCustomerLookupError);

        Assert.Equal(
            CoreResources.CardNotFound,
            vm.ErrorMessage);
    }

    [Fact]
    public async Task ClearCustomer_PreservesCartAndResetsLoyalty()
    {
        var context = new TestContext();

        var customer = CreateCustomer();

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.UseBonuses = true;

        vm.PointsToRedeem = Math.Min(
            10,
            vm.MaxRedeemableBonuses);

        vm.ClearCustomerCommand.Execute(null);

        Assert.Single(vm.CartItems);

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);
        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.False(vm.HasFoundCustomer);
        Assert.False(vm.HasRejectedCustomer);
        Assert.False(vm.HasCustomerLookupError);

        Assert.Empty(vm.CardNumberQuery);

        Assert.False(vm.UseBonuses);
        Assert.Equal(0, vm.PointsToRedeem);
        Assert.Equal(0, vm.EstimatedBonusPoints);

        Assert.Equal(vm.Subtotal, vm.FinalTotal);
    }

    [Fact]
    public async Task RegisterCustomer_UsesExistingDialogAndSelectsIssuedCard()
    {
        var context = new TestContext();

        var customer = CreateCustomer("New customer");
        var card = CreateCard(customer);

        var birthDate = new DateOnly(2000, 1, 2);

        context.Dialogs.Setup(dialog =>
                dialog.ShowEditor(null))
            .Returns(
                new CustomerInput(
                    customer.CustomerName,
                    birthDate));

        context.Customers.Setup(service =>
                service.RegisterCustomerAsync(
                    customer.CustomerName,
                    birthDate,
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<LoyaltyCard>.Success(card));

        context.SetupCustomerLookup(customer, card);

        await context.ViewModel.AddCustomerCommand.ExecuteAsync();

        var vm = context.ViewModel;

        Assert.Same(customer, vm.SelectedCustomer);
        Assert.Same(card, vm.SelectedCard);

        Assert.Same(customer, vm.FoundCustomer);
        Assert.Same(card, vm.FoundCard);

        Assert.True(vm.HasFoundCustomer);
        Assert.False(vm.HasCustomerLookupError);

        Assert.Equal("101", vm.CardNumberQuery);

        Assert.Equal(
            CoreResources.MsgSavedSuccessfully,
            vm.StatusMessage);

        context.Dialogs.Verify(
            dialog => dialog.ShowEditor(null),
            Times.Once);

        context.Customers.Verify(service =>
            service.RegisterCustomerAsync(
                customer.CustomerName,
                birthDate,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CancelRegistration_PreservesSelectedCustomer()
    {
        var context = new TestContext();

        var customer = CreateCustomer();
        var card = CreateCard(customer);

        await context.SelectCustomerAsync(customer, card);

        context.Dialogs.Setup(dialog =>
                dialog.ShowEditor(null))
            .Returns((CustomerInput?)null);

        await context.ViewModel.AddCustomerCommand.ExecuteAsync();

        Assert.Same(
            customer,
            context.ViewModel.SelectedCustomer);

        Assert.Same(
            customer,
            context.ViewModel.FoundCustomer);

        Assert.Same(
            card,
            context.ViewModel.FoundCard);

        context.Customers.Verify(service =>
            service.RegisterCustomerAsync(
                It.IsAny<string>(),
                It.IsAny<DateOnly?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RegistrationFailure_ReportsCoreErrorWithoutSelectingNewCustomer()
    {
        var context = new TestContext();

        context.Dialogs.Setup(dialog =>
                dialog.ShowEditor(null))
            .Returns(
                new CustomerInput("New customer", null));

        context.Customers.Setup(service =>
                service.RegisterCustomerAsync(
                    "New customer",
                    null,
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<LoyaltyCard>.Failure(
                    CoreResources.ErrorCustomerOperationFailed));

        await context.ViewModel.AddCustomerCommand.ExecuteAsync();

        var vm = context.ViewModel;

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);
        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.Equal(
            CoreResources.ErrorCustomerOperationFailed,
            vm.ErrorMessage);

        Assert.True(vm.HasGlobalError);
        Assert.False(vm.HasCustomerLookupError);

        Assert.Null(vm.StatusMessage);
    }

    // ==========================================
    // CART MANAGEMENT
    // ==========================================

    [Fact]
    public async Task AddSameDrinkTwice_IncreasesQuantityInsteadOfAddingRow()
    {
        var context = new TestContext();

        var drink = await context.AddDrinkAsync();

        context.ViewModel.AddToCartCommand.Execute(drink);

        var item = Assert.Single(
            context.ViewModel.CartItems);

        Assert.Equal(2, item.Quantity);

        Assert.Equal(
            7.60m,
            context.ViewModel.Subtotal);

        Assert.Equal(
            context.ViewModel.Subtotal,
            context.ViewModel.FinalTotal);
    }

    [Fact]
    public async Task CartQuantityCommands_ReplaceItemAndUpdateTotals()
    {
        var context = new TestContext();

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        var original = Assert.Single(vm.CartItems);

        vm.IncreaseQuantityCommand.Execute(original);

        var increased = Assert.Single(vm.CartItems);

        Assert.NotSame(original, increased);
        Assert.Equal(2, increased.Quantity);
        Assert.Equal(7.60m, vm.Subtotal);

        vm.DecreaseQuantityCommand.Execute(increased);

        var decreased = Assert.Single(vm.CartItems);

        Assert.Equal(1, decreased.Quantity);
        Assert.Equal(3.80m, vm.Subtotal);

        vm.DecreaseQuantityCommand.Execute(decreased);

        Assert.Empty(vm.CartItems);
        Assert.Equal(0m, vm.Subtotal);
        Assert.Equal(0m, vm.FinalTotal);

        Assert.False(vm.CheckoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task RemoveCartItem_DoesNotRemoveOtherItems()
    {
        var context = new TestContext();

        var coffee = CreateDrink();

        var tea = CreateDrink(
            2, "Tea", 2.80m, "Tea");

        await context.LoadCatalogAsync(coffee, tea);

        var vm = context.ViewModel;

        vm.AddToCartCommand.Execute(coffee);
        vm.AddToCartCommand.Execute(tea);

        vm.RemoveFromCartCommand.Execute(vm.CartItems[0]);

        var remaining = Assert.Single(vm.CartItems);

        Assert.Same(tea, remaining.Drink);
        Assert.Equal(2.80m, vm.Subtotal);
    }

    [Fact]
    public async Task ClearCart_PreservesCustomerButClearsTotalsAndRedemption()
    {
        var context = new TestContext();

        var customer = CreateCustomer();

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.UseBonuses = true;

        vm.PointsToRedeem = Math.Min(
            10,
            vm.MaxRedeemableBonuses);

        vm.ClearCartCommand.Execute(null);

        Assert.Empty(vm.CartItems);

        Assert.Same(customer, vm.SelectedCustomer);
        Assert.Same(customer, vm.FoundCustomer);

        Assert.False(vm.UseBonuses);
        Assert.Equal(0, vm.PointsToRedeem);

        Assert.Equal(0m, vm.Subtotal);
        Assert.Equal(0m, vm.BonusDiscount);
        Assert.Equal(0m, vm.FinalTotal);
        Assert.Equal(0, vm.EstimatedBonusPoints);
    }

    [Fact]
    public async Task AddToCart_RejectsUnknownInactiveAndInvalidDrink()
    {
        var context = new TestContext();

        var inactive = CreateDrink(
            2, "Inactive", 3m, "Coffee", false);

        var unknown = CreateDrink(
            3, "Unknown");

        await context.LoadCatalogAsync(
            CreateDrink(),
            inactive);

        var vm = context.ViewModel;

        foreach (object? parameter in new object?[]
                 {
                     null,
                     "wrong",
                     inactive,
                     unknown
                 })
        {
            Assert.False(
                vm.AddToCartCommand.CanExecute(parameter));

            vm.AddToCartCommand.Execute(parameter);
        }

        Assert.Empty(vm.CartItems);
    }

    [Fact]
    public async Task CartChanges_RaiseDependentPropertyNotifications()
    {
        var context = new TestContext();

        var drink = CreateDrink();

        await context.LoadCatalogAsync(drink);

        var vm = context.ViewModel;

        var changes = new List<string?>();

        vm.PropertyChanged += (_, args) =>
            changes.Add(args.PropertyName);

        vm.AddToCartCommand.Execute(drink);

        Assert.Contains(
            nameof(CashierViewModel.HasCartItems),
            changes);

        Assert.Contains(
            nameof(CashierViewModel.Subtotal),
            changes);

        Assert.Contains(
            nameof(CashierViewModel.FinalTotal),
            changes);

        Assert.Contains(
            nameof(CashierViewModel.CanCheckout),
            changes);

        Assert.True(vm.CheckoutCommand.CanExecute(null));
    }

    // ==========================================
    // BONUS CALCULATION AND REDEMPTION
    // ==========================================

    [Fact]
    public async Task WalkInOrder_DoesNotEarnOrRedeemLoyaltyBonuses()
    {
        var context = new TestContext();

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.UseBonuses = true;
        vm.PointsToRedeem = 50;
        Assert.False(vm.RedeemMaxBonusesCommand.CanExecute(null));
        vm.RedeemMaxBonusesCommand.Execute(null);

        Assert.False(vm.CanRedeemBonuses);
        Assert.False(vm.UseBonuses);

        Assert.Equal(0, vm.PointsToRedeem);
        Assert.Equal(0, vm.EstimatedBonusPoints);
        Assert.Equal(0m, vm.BonusDiscount);

        Assert.Equal(
            vm.Subtotal,
            vm.FinalTotal);
    }

    [Fact]
    public async Task LoyaltyOrder_UsesRealCoreBonusCalculations()
    {
        var context = new TestContext();

        var customer = CreateCustomer();

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        int expectedMax =
            context.Bonuses.CalculateMaxRedeemableBonuses(
                vm.Subtotal,
                customer.BonusBalance);

        Assert.True(expectedMax > 0);

        Assert.Equal(
            expectedMax,
            vm.MaxRedeemableBonuses);

        vm.UseBonuses = true;

        int points = Math.Min(10, expectedMax);

        vm.PointsToRedeem = points;

        decimal expectedTotal =
            context.Bonuses.CalculateFinalAmount(
                vm.Subtotal,
                points);

        Assert.Equal(points, vm.PointsToRedeem);

        Assert.Equal(
            expectedTotal,
            vm.FinalTotal);

        Assert.Equal(
            vm.Subtotal - expectedTotal,
            vm.BonusDiscount);

        Assert.Equal(
            context.Bonuses.CalculateEarnedBonuses(
                expectedTotal,
                null),
            vm.EstimatedBonusPoints);

        // A preview must not modify the stored customer balance.

        Assert.Equal(300, customer.BonusBalance);
    }

    [Theory]
    [InlineData(128)]
    [InlineData(10000)]
    public async Task MaxRedemption_EnablesBonusesAndUsesCoreLimit(int balance)
    {
        var context = new TestContext();
        var customer = CreateCustomer(bonusBalance: balance);
        await context.SelectCustomerAsync(customer, CreateCard(customer));
        await context.AddDrinkAsync();
        var vm = context.ViewModel;
        var expectedMax = context.Bonuses.CalculateMaxRedeemableBonuses(vm.Subtotal, balance);

        Assert.False(vm.UseBonuses);
        Assert.True(vm.RedeemMaxBonusesCommand.CanExecute(null));
        vm.RedeemMaxBonusesCommand.Execute(null);

        Assert.True(vm.UseBonuses);
        Assert.Equal(expectedMax, vm.PointsToRedeem);
        Assert.Equal(expectedMax, vm.MaxRedeemableBonuses);
        Assert.Equal(balance, vm.AvailableBonuses);
        Assert.Equal(expectedMax > 0 && expectedMax < balance, vm.HasLowerRedemptionLimit);
        Assert.Equal(context.Bonuses.CalculateFinalAmount(vm.Subtotal, expectedMax), vm.FinalTotal);
        Assert.Equal(vm.Subtotal - vm.FinalTotal, vm.BonusDiscount);
        Assert.Equal(context.Bonuses.CalculateEarnedBonuses(vm.FinalTotal, null), vm.EstimatedBonusPoints);
        Assert.True(vm.RedeemMaxBonusesCommand.CanExecute(null));

        vm.PointsToRedeem = 1;
        Assert.Equal(1, vm.PointsToRedeem);
        vm.RedeemMaxBonusesCommand.Execute(null);
        Assert.Equal(expectedMax, vm.PointsToRedeem);
        Assert.Equal(balance, customer.BonusBalance);
        context.Purchases.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true, true, 0)]
    [InlineData(false, true, 300)]
    [InlineData(true, false, 300)]
    public async Task MaxRedemption_BlocksIneligibleCustomerOrCard(bool customerActive, bool cardActive, int balance)
    {
        var context = new TestContext();
        var customer = CreateCustomer(bonusBalance: balance, isActive: customerActive);
        await context.SelectCustomerAsync(customer, CreateCard(customer, isActive: cardActive));
        await context.AddDrinkAsync();
        var vm = context.ViewModel;

        Assert.False(vm.RedeemMaxBonusesCommand.CanExecute(null));
        vm.RedeemMaxBonusesCommand.Execute(null);
        Assert.False(vm.UseBonuses);
        Assert.Equal(0, vm.PointsToRedeem);
        Assert.Equal(vm.Subtotal, vm.FinalTotal);
        Assert.Equal(balance, customer.BonusBalance);
    }

    [Fact]
    public async Task MaxRedemption_TracksCartAndIsNotStickyAfterCartGrows()
    {
        var context = new TestContext();
        var customer = CreateCustomer(bonusBalance: 10000);
        await context.SelectCustomerAsync(customer, CreateCard(customer));
        var vm = context.ViewModel;
        Assert.False(vm.RedeemMaxBonusesCommand.CanExecute(null));

        int notifications = 0;
        vm.RedeemMaxBonusesCommand.CanExecuteChanged += (_, _) => notifications++;

        var drink = await context.AddDrinkAsync();
        Assert.True(vm.RedeemMaxBonusesCommand.CanExecute(null));
        vm.AddToCartCommand.Execute(drink);
        vm.RedeemMaxBonusesCommand.Execute(null);
        int largerMaximum = vm.MaxRedeemableBonuses;
        Assert.Equal(largerMaximum, vm.PointsToRedeem);

        vm.DecreaseQuantityCommand.Execute(Assert.Single(vm.CartItems));
        int smallerMaximum = vm.MaxRedeemableBonuses;
        Assert.True(smallerMaximum < largerMaximum);
        Assert.Equal(smallerMaximum, vm.PointsToRedeem);
        vm.AddToCartCommand.Execute(drink);
        Assert.Equal(largerMaximum, vm.MaxRedeemableBonuses);
        Assert.Equal(smallerMaximum, vm.PointsToRedeem);

        vm.RedeemMaxBonusesCommand.Execute(null);
        Assert.Equal(largerMaximum, vm.PointsToRedeem);
        vm.ClearCartCommand.Execute(null);

        Assert.False(vm.RedeemMaxBonusesCommand.CanExecute(null));
        Assert.False(vm.UseBonuses);
        Assert.Equal(0, vm.PointsToRedeem);
        Assert.True(notifications > 0);
    }

    [Fact]
    public async Task MaxRedemption_BlocksDuringCheckoutAndPassesSelectedPointsToPurchase()
    {
        var context = new TestContext();
        var customer = CreateCustomer(bonusBalance: 128);
        await context.SelectCustomerAsync(customer, CreateCard(customer));
        await context.AddDrinkAsync();
        var vm = context.ViewModel;
        vm.RedeemMaxBonusesCommand.Execute(null);
        int points = vm.PointsToRedeem;
        var receipt = CreateReceipt(vm);
        var pending = new TaskCompletionSource<PurchaseResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        PurchaseRequest? request = null;
        context.Purchases.Setup(service => service.ProcessPurchaseAsync(
            It.IsAny<PurchaseRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PurchaseRequest, CancellationToken>((value, _) => request = value)
            .Returns(pending.Task);

        var checkout = vm.CheckoutCommand.ExecuteAsync();
        try
        {
            Assert.True(vm.IsBusy);
            Assert.False(vm.RedeemMaxBonusesCommand.CanExecute(null));
            vm.RedeemMaxBonusesCommand.Execute(null);
            Assert.Equal(points, vm.PointsToRedeem);
            Assert.NotNull(request);
            Assert.Equal(points, request!.BonusesToSpend);
        }
        finally
        {
            pending.TrySetResult(receipt);
            await checkout;
        }

        Assert.False(vm.RedeemMaxBonusesCommand.CanExecute(null));
        Assert.False(vm.UseBonuses);
        Assert.Equal(0, vm.PointsToRedeem);
    }

    [Fact]
    public async Task PointsToRedeem_IsClampedToCoreMaximumAndZero()
    {
        var context = new TestContext();

        var customer = CreateCustomer(
            bonusBalance: 10000);

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        Assert.True(vm.MaxRedeemableBonuses > 0);

        Assert.True(
            vm.MaxRedeemableBonuses < customer.BonusBalance);

        vm.UseBonuses = true;
        vm.PointsToRedeem = int.MaxValue;

        Assert.Equal(
            vm.MaxRedeemableBonuses,
            vm.PointsToRedeem);

        Assert.True(vm.FinalTotal >= 0m);

        vm.PointsToRedeem = -5;

        Assert.Equal(0, vm.PointsToRedeem);
        Assert.Equal(0m, vm.BonusDiscount);

        Assert.Equal(
            vm.Subtotal,
            vm.FinalTotal);
    }

    [Fact]
    public async Task ReducingCart_AdjustsPointsToNewMaximum()
    {
        var context = new TestContext();

        var customer = CreateCustomer(
            bonusBalance: 10000);

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        var drink = await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.AddToCartCommand.Execute(drink);

        vm.UseBonuses = true;

        vm.PointsToRedeem = vm.MaxRedeemableBonuses;

        int oldMaximum = vm.MaxRedeemableBonuses;

        vm.DecreaseQuantityCommand.Execute(
            Assert.Single(vm.CartItems));

        Assert.True(
            vm.MaxRedeemableBonuses < oldMaximum);

        Assert.Equal(
            vm.MaxRedeemableBonuses,
            vm.PointsToRedeem);

        Assert.Equal(
            context.Bonuses.CalculateFinalAmount(
                vm.Subtotal,
                vm.PointsToRedeem),
            vm.FinalTotal);
    }

    [Fact]
    public async Task DisablingBonuses_RestoresFullPriceAndRecalculatesEarnedPoints()
    {
        var context = new TestContext();

        var customer = CreateCustomer();

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.UseBonuses = true;

        vm.PointsToRedeem = Math.Min(
            10,
            vm.MaxRedeemableBonuses);

        vm.UseBonuses = false;

        Assert.Equal(0, vm.PointsToRedeem);
        Assert.Equal(0m, vm.BonusDiscount);

        Assert.Equal(
            vm.Subtotal,
            vm.FinalTotal);

        Assert.Equal(
            context.Bonuses.CalculateEarnedBonuses(
                vm.Subtotal,
                null),
            vm.EstimatedBonusPoints);
    }

    [Fact]
    public async Task CustomerWithZeroBalance_CannotRedeemButCanEarnBonuses()
    {
        var context = new TestContext();

        var customer = CreateCustomer(
            bonusBalance: 0);

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        await context.AddDrinkAsync();

        Assert.False(
            context.ViewModel.CanRedeemBonuses);

        Assert.Equal(
            0,
            context.ViewModel.MaxRedeemableBonuses);

        Assert.Equal(
            context.Bonuses.CalculateEarnedBonuses(
                context.ViewModel.Subtotal,
                null),
            context.ViewModel.EstimatedBonusPoints);
    }

    // ==========================================
    // CHECKOUT AND PURCHASE CONFIRMATION
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task SuccessfulWalkInCheckout_PassesEmployeeIdAndResetsOrder(
        UserRole role)
    {
        var context = new TestContext(role);

        var drink = await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.AddToCartCommand.Execute(drink);

        var receipt = CreateReceipt(vm);

        PurchaseRequest? request = null;

        context.Purchases.Setup(service =>
                service.ProcessPurchaseAsync(
                    It.IsAny<PurchaseRequest>(),
                    It.IsAny<CancellationToken>()))
            .Callback<PurchaseRequest, CancellationToken>(
                (value, _) => request = value)
            .ReturnsAsync(receipt);

        await vm.CheckoutCommand.ExecuteAsync();

        Assert.NotNull(request);

        Assert.Equal(42, request!.EmployeeId);
        Assert.Null(request.CardId);
        Assert.Equal(0, request.BonusesToSpend);

        Assert.Equal(
            2,
            Assert.Single(request.Items).Quantity);

        Assert.Same(
            receipt,
            Assert.Single(context.Confirmations));

        Assert.Same(
            receipt,
            vm.LastPurchaseResult);

        Assert.Empty(vm.CartItems);
        Assert.Equal(0m, vm.FinalTotal);

        Assert.Equal(
            CoreResources.MsgPurchaseCompleted,
            vm.StatusMessage);

        Assert.Empty(context.CheckoutErrors);

        Assert.False(vm.IsBusy);

        context.Purchases.Verify(service =>
            service.ProcessPurchaseAsync(
                It.IsAny<PurchaseRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task SuccessfulLoyaltyCheckout_PassesCardAndPointsAndResetsCustomer()
    {
        var context = new TestContext();

        var customer = CreateCustomer();
        var card = CreateCard(customer);

        await context.SelectCustomerAsync(customer, card);

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.UseBonuses = true;

        int points = Math.Min(
            10,
            vm.MaxRedeemableBonuses);

        vm.PointsToRedeem = points;

        var receipt = CreateReceipt(vm);

        PurchaseRequest? request = null;

        context.Purchases.Setup(service =>
                service.ProcessPurchaseAsync(
                    It.IsAny<PurchaseRequest>(),
                    It.IsAny<CancellationToken>()))
            .Callback<PurchaseRequest, CancellationToken>(
                (value, _) => request = value)
            .ReturnsAsync(receipt);

        await vm.CheckoutCommand.ExecuteAsync();

        Assert.NotNull(request);

        Assert.Equal<int?>(
            card.Id,
            request!.CardId);

        Assert.Equal(points, request.BonusesToSpend);
        Assert.Equal(42, request.EmployeeId);

        Assert.Same(
            receipt,
            Assert.Single(context.Confirmations));

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);

        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.False(vm.HasFoundCustomer);
        Assert.False(vm.HasRejectedCustomer);
        Assert.False(vm.HasCustomerLookupError);

        Assert.Empty(vm.CardNumberQuery);
        Assert.Empty(vm.CartItems);

        Assert.False(vm.UseBonuses);
        Assert.Equal(0, vm.PointsToRedeem);
        Assert.Equal(0, vm.EstimatedBonusPoints);
    }

    [Fact]
    public async Task CheckoutWithUnresolvedCard_BlocksPurchaseInsteadOfSellingAsWalkIn()
    {
        var context = new TestContext();

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.CardNumberQuery = "999";

        await vm.CheckoutCommand.ExecuteAsync();

        Assert.Single(vm.CartItems);

        Assert.Equal(
            CoreResources.ErrorCustomerInvalidInput,
            vm.ErrorMessage);

        Assert.Equal(
            CoreResources.ErrorCustomerInvalidInput,
            Assert.Single(context.CheckoutErrors));

        Assert.Empty(context.Confirmations);

        context.Purchases.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CheckoutAfterSessionEnds_DoesNotCallPurchaseService()
    {
        var context = new TestContext();

        await context.AddDrinkAsync();

        await context.Auth.LogoutAsync();

        Assert.False(
            context.ViewModel.CheckoutCommand.CanExecute(null));

        await context.ViewModel.CheckoutCommand.ExecuteAsync();

        context.Purchases.VerifyNoOtherCalls();

        Assert.Empty(context.Confirmations);
    }

    [Fact]
    public async Task PurchaseFailure_PreservesCartCustomerAndRedemption()
    {
        var context = new TestContext();

        var customer = CreateCustomer();
        var card = CreateCard(customer);

        await context.SelectCustomerAsync(customer, card);

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.UseBonuses = true;

        vm.PointsToRedeem = Math.Min(
            10,
            vm.MaxRedeemableBonuses);

        int points = vm.PointsToRedeem;
        decimal total = vm.FinalTotal;

        var originalItem = Assert.Single(vm.CartItems);

        context.Purchases.Setup(service =>
                service.ProcessPurchaseAsync(
                    It.IsAny<PurchaseRequest>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                PurchaseResult.Failure(
                    CoreResources.ErrorTransactionRollback));

        await vm.CheckoutCommand.ExecuteAsync();

        Assert.Same(
            originalItem,
            Assert.Single(vm.CartItems));

        Assert.Same(customer, vm.SelectedCustomer);
        Assert.Same(card, vm.SelectedCard);

        Assert.Same(customer, vm.FoundCustomer);
        Assert.Same(card, vm.FoundCard);

        Assert.True(vm.UseBonuses);
        Assert.Equal(points, vm.PointsToRedeem);
        Assert.Equal(total, vm.FinalTotal);

        Assert.Equal(
            CoreResources.ErrorTransactionRollback,
            vm.ErrorMessage);

        Assert.Equal(
            CoreResources.ErrorTransactionRollback,
            Assert.Single(context.CheckoutErrors));

        Assert.True(vm.HasGlobalError);
        Assert.False(vm.HasCustomerLookupError);

        Assert.Null(vm.LastPurchaseResult);
        Assert.Null(vm.StatusMessage);

        Assert.Empty(context.Confirmations);

        Assert.False(vm.IsBusy);

        Assert.True(vm.CheckoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task PurchaseException_ShowsResourceErrorAndPreservesOrder()
    {
        var context = new TestContext();

        await context.AddDrinkAsync();

        context.Purchases.Setup(service =>
                service.ProcessPurchaseAsync(
                    It.IsAny<PurchaseRequest>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new InvalidOperationException(
                    "Technical test error"));

        await context.ViewModel.CheckoutCommand.ExecuteAsync();

        Assert.Single(context.ViewModel.CartItems);

        Assert.Equal(
            CoreResources.ErrorPurchaseProcessingFailed,
            context.ViewModel.ErrorMessage);

        Assert.Equal(
            CoreResources.ErrorPurchaseProcessingFailed,
            Assert.Single(context.CheckoutErrors));

        Assert.Empty(context.Confirmations);

        Assert.False(context.ViewModel.IsBusy);
    }

    [Fact]
    public async Task BusyCheckout_BlocksDuplicateCheckoutAndCartChanges()
    {
        var context = new TestContext();

        var drink = await context.AddDrinkAsync();

        var vm = context.ViewModel;

        var receipt = CreateReceipt(vm);

        var pending = new TaskCompletionSource<PurchaseResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        context.Purchases.Setup(service =>
                service.ProcessPurchaseAsync(
                    It.IsAny<PurchaseRequest>(),
                    It.IsAny<CancellationToken>()))
            .Returns(pending.Task);

        Task firstCheckout =
            vm.CheckoutCommand.ExecuteAsync();

        try
        {
            Assert.True(vm.IsBusy);

            Assert.False(
                vm.CheckoutCommand.CanExecute(null));

            Assert.False(
                vm.AddToCartCommand.CanExecute(drink));

            Assert.False(
                vm.ClearCartCommand.CanExecute(null));

            // RelayCommand.Execute does not check CanExecute itself.

            vm.AddToCartCommand.Execute(drink);

            vm.ClearCartCommand.Execute(null);

            await vm.CheckoutCommand.ExecuteAsync();

            Assert.Equal(
                1,
                Assert.Single(vm.CartItems).Quantity);

            context.Purchases.Verify(service =>
                service.ProcessPurchaseAsync(
                    It.IsAny<PurchaseRequest>(),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
        finally
        {
            pending.TrySetResult(receipt);

            await firstCheckout;
        }

        Assert.Empty(vm.CartItems);
        Assert.False(vm.IsBusy);

        Assert.Single(context.Confirmations);
    }

    [Fact]
    public async Task ConfirmationFailure_DoesNotRestoreCommittedOrderOrRepeatCheckout()
    {
        var context = new TestContext();

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        var receipt = CreateReceipt(vm);

        bool wasEmptyBeforeDialog = false;

        context.ConfirmationAction = _ =>
        {
            wasEmptyBeforeDialog =
                vm.CartItems.Count == 0;

            throw new InvalidOperationException(
                "Receipt window unavailable");
        };

        context.Purchases.Setup(service =>
                service.ProcessPurchaseAsync(
                    It.IsAny<PurchaseRequest>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(receipt);

        await vm.CheckoutCommand.ExecuteAsync();

        await vm.CheckoutCommand.ExecuteAsync();

        Assert.True(wasEmptyBeforeDialog);

        Assert.Empty(vm.CartItems);

        Assert.Same(
            receipt,
            vm.LastPurchaseResult);

        Assert.Equal(
            CoreResources.MsgPurchaseCompleted,
            vm.StatusMessage);

        Assert.True(vm.HasError);

        Assert.False(
            vm.CheckoutCommand.CanExecute(null));

        context.Purchases.Verify(service =>
            service.ProcessPurchaseAsync(
                It.IsAny<PurchaseRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // ==========================================
    // SESSION LIFECYCLE
    // ==========================================

    [Fact]
    public async Task LogoutAndRefreshPermissions_ClearsPosState()
    {
        var context = new TestContext();

        var customer = CreateCustomer();

        await context.SelectCustomerAsync(
            customer,
            CreateCard(customer));

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        vm.UseBonuses = true;

        vm.PointsToRedeem = Math.Min(
            10,
            vm.MaxRedeemableBonuses);

        await context.Auth.LogoutAsync();

        vm.RefreshPermissions();

        Assert.False(context.Session.IsAuthenticated);
        Assert.False(vm.IsAuthenticated);
        Assert.False(vm.CanOperate);
        Assert.False(vm.RedeemMaxBonusesCommand.CanExecute(null));
        vm.RedeemMaxBonusesCommand.Execute(null);
        Assert.Equal(0, vm.PointsToRedeem);

        Assert.Empty(vm.CartItems);
        Assert.Empty(vm.AvailableDrinks);
        Assert.Empty(vm.FilteredDrinks);

        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);
        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.False(vm.HasFoundCustomer);
        Assert.False(vm.HasRejectedCustomer);
        Assert.False(vm.HasCustomerLookupError);

        Assert.Null(vm.CustomerLookupError);

        Assert.Empty(vm.CardNumberQuery);

        Assert.Equal(0, vm.PointsToRedeem);
        Assert.Equal(0m, vm.FinalTotal);

        Assert.Null(vm.LastPurchaseResult);
    }

    [Fact]
    public async Task SessionEndsWhileCheckoutIsPending_DoesNotDisplayPreviousReceipt()
    {
        var context = new TestContext();

        await context.AddDrinkAsync();

        var vm = context.ViewModel;

        var receipt = CreateReceipt(vm);

        var pending = new TaskCompletionSource<PurchaseResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        context.Purchases.Setup(service =>
                service.ProcessPurchaseAsync(
                    It.IsAny<PurchaseRequest>(),
                    It.IsAny<CancellationToken>()))
            .Returns(pending.Task);

        Task checkout =
            vm.CheckoutCommand.ExecuteAsync();

        await context.Auth.LogoutAsync();

        pending.SetResult(receipt);

        await checkout;

        Assert.Empty(context.Confirmations);
        Assert.Empty(vm.CartItems);

        Assert.Null(vm.LastPurchaseResult);

        Assert.Null(vm.FoundCustomer);
        Assert.Null(vm.FoundCard);

        Assert.False(vm.IsAuthenticated);
        Assert.False(vm.IsBusy);
    }

    // ==========================================
    // TEST DATA AND CONTEXT
    // ==========================================

    private static Drink CreateDrink(
        int id = 1,
        string name = "Cappuccino",
        decimal price = 3.80m,
        string type = "Coffee",
        bool isActive = true)
    {
        return new Drink(
            name,
            price,
            type,
            isActive)
        {
            Id = id
        };
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CustomerRefresh_BlocksCheckoutForInactiveAccountOrBlockedCard(
        bool customerActive, bool cardActive)
    {
        var context = new TestContext(UserRole.Manager);
        var customer = CreateCustomer();
        var card = CreateCard(customer);
        await context.SelectCustomerAsync(customer, card);
        await context.AddDrinkAsync();
        var vm = context.ViewModel;
        var line = Assert.Single(vm.CartItems);
        vm.UseBonuses = true;
        vm.PointsToRedeem = 10;
        Assert.True(vm.CheckoutCommand.CanExecute(null));

        var updated = CreateCustomer(isActive: customerActive);
        var updatedCard = CreateCard(updated, isActive: cardActive);
        context.SetupCustomerLookup(updated, updatedCard);
        vm.InvalidateCustomerSelection();
        Assert.False(vm.CheckoutCommand.CanExecute(null));

        await vm.EnsureLoadedAsync();

        Assert.Same(updated, vm.FoundCustomer);
        Assert.Same(updatedCard, vm.FoundCard);
        Assert.True(vm.HasRejectedCustomer);
        Assert.Null(vm.SelectedCustomer);
        Assert.Null(vm.SelectedCard);
        Assert.False(vm.HasActiveCard);
        Assert.False(vm.UseBonuses);
        Assert.Equal(0, vm.PointsToRedeem);
        Assert.Same(line, Assert.Single(vm.CartItems));
        Assert.False(vm.CheckoutCommand.CanExecute(null));
        await vm.CheckoutCommand.ExecuteAsync();
        context.Purchases.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CustomerRefresh_UpdatesProfileAndBalanceWithoutLosingCartOrValidRedemption()
    {
        var context = new TestContext(UserRole.Manager);
        var customer = CreateCustomer(bonusBalance: 300);
        await context.SelectCustomerAsync(customer, CreateCard(customer));
        await context.AddDrinkAsync();
        var vm = context.ViewModel;
        var line = Assert.Single(vm.CartItems);
        vm.UseBonuses = true;
        vm.PointsToRedeem = 40;

        var updated = CreateCustomer("Corrected name", bonusBalance: 20);
        var card = CreateCard(updated);
        context.SetupCustomerLookup(updated, card);
        vm.InvalidateCustomerSelection();
        await vm.EnsureLoadedAsync();

        Assert.Same(updated, vm.SelectedCustomer);
        Assert.Same(card, vm.SelectedCard);
        Assert.Equal(20, vm.AvailableBonuses);
        Assert.Equal(20, vm.PointsToRedeem);
        Assert.True(vm.UseBonuses);
        Assert.Equal(CoreResources.MsgCustomerBonusSelectionUpdated, vm.StatusMessage);
        Assert.Same(line, Assert.Single(vm.CartItems));
        Assert.Equal(context.Bonuses.CalculateFinalAmount(vm.Subtotal, 20), vm.FinalTotal);
        Assert.True(vm.CheckoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task CustomerRefresh_FailureBlocksCheckoutUntilRetryOrExplicitClear()
    {
        var context = new TestContext(UserRole.Manager);
        var customer = CreateCustomer();
        var card = CreateCard(customer);
        await context.SelectCustomerAsync(customer, card);
        await context.AddDrinkAsync();
        var vm = context.ViewModel;
        vm.InvalidateCustomerSelection();

        context.Customers.Setup(s => s.GetCustomerByCardAsync(card.Id,
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<Customer>.Failure(CoreResources.ErrorCustomerOperationFailed));
        await vm.EnsureLoadedAsync();
        Assert.Null(vm.SelectedCustomer);
        Assert.Equal(card.Id.ToString(), vm.CardNumberQuery);
        Assert.True(vm.HasCustomerLookupError);
        Assert.False(vm.CheckoutCommand.CanExecute(null));

        await vm.FindCustomerCommand.ExecuteAsync();
        Assert.False(vm.CheckoutCommand.CanExecute(null));
        Assert.Single(vm.CartItems);

        context.SetupCustomerLookup(customer, card);
        await vm.EnsureLoadedAsync();
        Assert.True(vm.HasActiveCard);
        Assert.True(vm.CheckoutCommand.CanExecute(null));

        vm.InvalidateCustomerSelection();
        vm.ClearCustomerCommand.Execute(null);
        Assert.Empty(vm.CardNumberQuery);
        Assert.True(vm.CheckoutCommand.CanExecute(null));
        Assert.Single(vm.CartItems);
    }

    [Fact]
    public async Task CustomerRefresh_WithoutSelectedCardKeepsWalkInOrder()
    {
        var context = new TestContext(UserRole.Manager);
        await context.AddDrinkAsync();
        var vm = context.ViewModel;
        vm.InvalidateCustomerSelection();
        await vm.EnsureLoadedAsync();
        Assert.True(vm.CheckoutCommand.CanExecute(null));
        Assert.Single(vm.CartItems);
        context.Customers.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CustomerRefresh_ReactivatedCardBecomesEligibleAgain()
    {
        var context = new TestContext(UserRole.Manager);
        var customer = CreateCustomer();
        await context.SelectCustomerAsync(customer, CreateCard(customer, isActive: false));
        await context.AddDrinkAsync();
        var vm = context.ViewModel;
        Assert.True(vm.HasRejectedCustomer);

        var active = CreateCard(customer);
        context.SetupCustomerLookup(customer, active);
        vm.InvalidateCustomerSelection();
        await vm.EnsureLoadedAsync();

        Assert.Same(active, vm.SelectedCard);
        Assert.False(vm.HasRejectedCustomer);
        Assert.True(vm.CheckoutCommand.CanExecute(null));
        Assert.Single(vm.CartItems);
    }

    private static Customer CreateCustomer(
        string name = "Anna Peterson",
        int bonusBalance = 300,
        bool isActive = true)
    {
        return new Customer(
            1,
            name,
            bonusBalance,
            isActive: isActive)
        {
            Id = 11
        };
    }

    private static LoyaltyCard CreateCard(
        Customer customer,
        int id = 101,
        bool isActive = true)
    {
        return new LoyaltyCard(
            customer.Id,
            isActive)
        {
            Id = id
        };
    }

    private static PurchaseResult CreateReceipt(
        CashierViewModel vm)
    {
        int pointsSpent =
            vm.UseBonuses
                ? vm.PointsToRedeem
                : 0;

        int newBalance =
            vm.HasActiveCard
                ? vm.AvailableBonuses -
                  pointsSpent +
                  vm.EstimatedBonusPoints
                : 0;

        return PurchaseResult.Success(
            purchaseId: 1042,
            totalAmount: vm.FinalTotal,
            bonusesSpent: pointsSpent,
            bonusesEarned: vm.EstimatedBonusPoints,
            updatedBonusBalance: newBalance,
            items: vm.CartItems
                .Select(item =>
                    new CartItem(
                        item.Drink,
                        item.Quantity))
                .ToArray(),
            customerName: vm.SelectedCustomer?.CustomerName);
    }

    // ==========================================
    // TEST CONTEXT
    // ==========================================

    private sealed class TestContext
    {
        public EmployeeSession Session { get; }
            = new();

        public AuthService Auth { get; }

        public BonusService Bonuses { get; }
            = new();

        public Mock<ICustomerService> Customers { get; }
            = new(MockBehavior.Strict);

        public Mock<IDrinkService> Drinks { get; }
            = new(MockBehavior.Strict);

        public Mock<ICustomerDialogService> Dialogs { get; }
            = new(MockBehavior.Strict);

        public Mock<IPurchaseService> Purchases { get; }
            = new(MockBehavior.Strict);

        public List<PurchaseResult> Confirmations { get; }
            = new();

        public List<string> CheckoutErrors { get; }
            = new();

        public Action<PurchaseResult>? ConfirmationAction
        {
            get;
            set;
        }

        public CashierViewModel ViewModel { get; }

        public TestContext(
            UserRole role = UserRole.Cashier)
        {
            var employee = new Employee(
                "test_employee",
                role,
                role == UserRole.Manager
                    ? "test_password_not_used"
                    : null,
                true)
            {
                Id = 42
            };

            Session.SetCurrentEmployee(employee);

            var employees =
                new Mock<IEmployeeRepository>(
                    MockBehavior.Strict);

            var logs = new Mock<ILogService>();

            Auth = new AuthService(
                employees.Object,
                logs.Object,
                Session);

            Customers.Setup(service => service.GetCategoryNamesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult<IReadOnlyDictionary<int, string>>.Success(
                    new Dictionary<int, string> { [1] = "Basic" }));

            ViewModel = new CashierViewModel(
                Customers.Object,
                Drinks.Object,
                Bonuses,
                Auth,
                Session,
                Dialogs.Object,
                Purchases.Object,
                result =>
                {
                    Confirmations.Add(result);

                    ConfirmationAction?.Invoke(result);
                },
                message =>
                    CheckoutErrors.Add(message));
        }

        public async Task LoadCatalogAsync(
            params Drink[] drinks)
        {
            Drinks.Setup(service =>
                    service.GetAvailableDrinksAsync(
                        It.IsAny<CancellationToken>()))
                .ReturnsAsync(
                    OperationResult<IReadOnlyList<Drink>>
                        .Success(drinks));

            await ViewModel.LoadAsync();
        }

        public async Task<Drink> AddDrinkAsync()
        {
            Drink drink = CreateDrink();

            await LoadCatalogAsync(drink);

            ViewModel.AddToCartCommand.Execute(drink);

            Assert.Single(ViewModel.CartItems);

            return drink;
        }

        public void SetupCustomerLookup(
            Customer customer,
            LoyaltyCard card)
        {
            Customers.Setup(service =>
                    service.GetCustomerByCardAsync(
                        card.Id,
                        It.IsAny<CancellationToken>()))
                .ReturnsAsync(
                    OperationResult<Customer>
                        .Success(customer));

            Customers.Setup(service =>
                    service.GetCustomerCardsAsync(
                        customer.Id,
                        It.IsAny<CancellationToken>()))
                .ReturnsAsync(
                    OperationResult<IReadOnlyList<LoyaltyCard>>
                        .Success(new[] { card }));
        }

        public async Task SelectCustomerAsync(
            Customer customer,
            LoyaltyCard card)
        {
            SetupCustomerLookup(customer, card);

            ViewModel.CardNumberQuery =
                card.Id.ToString(
                    System.Globalization.CultureInfo.InvariantCulture);

            await ViewModel.FindCustomerCommand.ExecuteAsync();
        }
    }
}