using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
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
using CoffeeLoyalty.WPF.Views;
using Moq;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class MainViewModelTests
{
    // ==========================================
    // INITIAL NAVIGATION
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public void Constructor_SelectsPosByDefault(UserRole role)
    {
        // Arrange & Act
        var context = CreateContext(role);

        // Assert
        Assert.Equal(
            NavigationSection.Pos,
            context.ViewModel.SelectedSection);

        Assert.Same(
            context.CashierViewModel,
            context.ViewModel.CurrentViewModel);

        Assert.True(context.ViewModel.CanAccessPos);
        Assert.True(context.ViewModel.IsShellEnabled);
    }

    // ==========================================
    // CASHIER NAVIGATION PERMISSIONS
    // ==========================================

    [Fact]
    public void Cashier_CanAccessPosAndCustomersOnly()
    {
        // Arrange
        var context = CreateContext(UserRole.Cashier);
        var viewModel = context.ViewModel;

        // Assert
        Assert.True(viewModel.IsCashier);
        Assert.False(viewModel.IsManager);

        Assert.True(viewModel.CanAccessPos);
        Assert.True(viewModel.CanAccessCustomers);

        Assert.False(viewModel.CanAccessDrinks);
        Assert.False(viewModel.CanAccessLogs);
        Assert.False(viewModel.CanAccessImportExport);
        Assert.False(viewModel.CanAccessSettings);
    }

    [Theory]
    [InlineData(NavigationSection.Drinks)]
    [InlineData(NavigationSection.Logs)]
    [InlineData(NavigationSection.ImportExport)]
    [InlineData(NavigationSection.Settings)]
    public void Cashier_CannotNavigateToRestrictedSection(
        NavigationSection restrictedSection)
    {
        // Arrange
        var context = CreateContext(UserRole.Cashier);
        var viewModel = context.ViewModel;

        viewModel.SelectedSection = NavigationSection.Customers;

        var originalSection = viewModel.SelectedSection;
        var originalViewModel = viewModel.CurrentViewModel;

        // Act
        viewModel.SelectedSection = restrictedSection;

        // Assert
        Assert.False(
            viewModel.CanNavigate(restrictedSection));

        Assert.Equal(
            originalSection,
            viewModel.SelectedSection);

        Assert.Same(
            originalViewModel,
            viewModel.CurrentViewModel);
    }

    // ==========================================
    // MANAGER NAVIGATION PERMISSIONS
    // ==========================================

    [Fact]
    public void Manager_CanAccessAllSections()
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        // Assert
        Assert.True(viewModel.IsManager);
        Assert.False(viewModel.IsCashier);

        Assert.True(viewModel.CanAccessPos);
        Assert.True(viewModel.CanAccessCustomers);
        Assert.True(viewModel.CanAccessDrinks);
        Assert.True(viewModel.CanAccessLogs);
        Assert.True(viewModel.CanAccessImportExport);
        Assert.True(viewModel.CanAccessSettings);
    }

    [Theory]
    [InlineData(NavigationSection.Pos)]
    [InlineData(NavigationSection.Customers)]
    [InlineData(NavigationSection.Drinks)]
    [InlineData(NavigationSection.Logs)]
    [InlineData(NavigationSection.ImportExport)]
    [InlineData(NavigationSection.Settings)]
    public void Manager_CanNavigateToEverySection(
        NavigationSection section)
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        // Act
        viewModel.SelectedSection = section;

        // Assert
        Assert.True(viewModel.CanNavigate(section));

        Assert.Equal(
            section,
            viewModel.SelectedSection);

        Assert.NotNull(viewModel.CurrentViewModel);
    }

    // ==========================================
    // EXISTING CUSTOMERS INTEGRATION
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public void CustomersNavigation_ReusesExistingViewModel(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);
        var viewModel = context.ViewModel;

        // Act
        viewModel.SelectedSection = NavigationSection.Customers;

        // Assert
        Assert.Same(
            context.CustomersViewModel,
            viewModel.CurrentViewModel);

        // Navigate away and return.

        viewModel.SelectedSection = NavigationSection.Pos;
        viewModel.SelectedSection = NavigationSection.Customers;

        Assert.Same(
            context.CustomersViewModel,
            viewModel.CurrentViewModel);
    }

    // ==========================================
    // PROPERTY CHANGE NOTIFICATIONS
    // ==========================================

    [Fact]
    public void Navigation_RaisesRequiredPropertyNotifications()
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        var changedProperties = new List<string?>();

        viewModel.PropertyChanged += (_, args) =>
            changedProperties.Add(args.PropertyName);

        // Act
        viewModel.SelectedSection = NavigationSection.Customers;

        // Assert
        Assert.Contains(
            nameof(MainViewModel.SelectedSection),
            changedProperties);

        Assert.Contains(
            nameof(MainViewModel.CurrentViewModel),
            changedProperties);

        Assert.Contains(
            nameof(MainViewModel.ActiveSectionTitle),
            changedProperties);
    }

    // ==========================================
    // EMPLOYEE SESSION INFORMATION
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier, "Cashier")]
    [InlineData(UserRole.Manager, "Manager")]
    public void MainViewModel_ExposesEmployeeInformation(
        UserRole role,
        string expectedRole)
    {
        // Arrange
        var context = CreateContext(role);

        // Assert
        Assert.Equal(
            "test_employee",
            context.ViewModel.CurrentEmployeeName);

        Assert.Equal(
            expectedRole,
            context.ViewModel.CurrentRoleDisplay);

        Assert.True(context.AuthService.IsAuthenticated);
    }

    // ==========================================
    // INVALID NAVIGATION
    // ==========================================

    [Fact]
    public void Navigation_RejectsInvalidSection()
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        var originalViewModel = viewModel.CurrentViewModel;

        var invalidSection = (NavigationSection)999;

        // Act
        viewModel.SelectedSection = invalidSection;

        // Assert
        Assert.False(viewModel.CanNavigate(invalidSection));

        Assert.Equal(
            NavigationSection.Pos,
            viewModel.SelectedSection);

        Assert.Same(
            originalViewModel,
            viewModel.CurrentViewModel);
    }

    // ==========================================
    // LOGOUT AND SESSION CLEANUP
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_ClearsRealCoreSession(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);
        var viewModel = context.ViewModel;

        viewModel.SelectedSection = NavigationSection.Customers;

        Assert.True(context.Session.IsAuthenticated);
        Assert.NotNull(context.Session.CurrentEmployee);

        // Act
        await viewModel.LogoutCommand.ExecuteAsync();

        // Assert: real Core session.

        Assert.False(context.Session.IsAuthenticated);
        Assert.Null(context.Session.CurrentEmployee);
        Assert.Null(context.Session.CurrentRole);

        // Assert: authentication service.

        Assert.False(context.AuthService.IsAuthenticated);
        Assert.Null(context.AuthService.CurrentEmployee);
        Assert.Null(context.AuthService.CurrentRole);

        // Assert: presentation state.

        Assert.False(viewModel.IsCashier);
        Assert.False(viewModel.IsManager);
        Assert.False(viewModel.IsShellEnabled);
        Assert.False(viewModel.IsLoggingOut);

        Assert.Empty(viewModel.CurrentEmployeeName);
        Assert.Empty(viewModel.CurrentRoleDisplay);

        Assert.Equal(
            NavigationSection.Pos,
            viewModel.SelectedSection);

        Assert.Same(
            context.CashierViewModel,
            viewModel.CurrentViewModel);

        Assert.False(
            viewModel.LogoutCommand.CanExecute(null));
    }

    // ==========================================
    // NAVIGATION AFTER LOGOUT
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_RevokesAllNavigationAccess(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);
        var viewModel = context.ViewModel;

        // Act
        await viewModel.LogoutCommand.ExecuteAsync();

        // Assert
        Assert.False(viewModel.CanAccessPos);
        Assert.False(viewModel.CanAccessCustomers);
        Assert.False(viewModel.CanAccessDrinks);
        Assert.False(viewModel.CanAccessLogs);
        Assert.False(viewModel.CanAccessImportExport);
        Assert.False(viewModel.CanAccessSettings);

        var currentViewModel = viewModel.CurrentViewModel;

        foreach (var section in Enum.GetValues<NavigationSection>())
        {
            Assert.False(viewModel.CanNavigate(section));

            viewModel.SelectedSection = section;

            Assert.Equal(
                NavigationSection.Pos,
                viewModel.SelectedSection);

            Assert.Same(
                currentViewModel,
                viewModel.CurrentViewModel);
        }
    }

    // ==========================================
    // LOGOUT SUCCESS EVENT
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_RaisesEventAfterSessionCleanup(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);
        var viewModel = context.ViewModel;

        int eventCount = 0;
        bool sessionClearedWhenEventRaised = false;

        viewModel.LogoutSucceeded += (_, _) =>
        {
            eventCount++;

            sessionClearedWhenEventRaised =
                !context.Session.IsAuthenticated &&
                context.Session.CurrentEmployee is null &&
                context.Session.CurrentRole is null;
        };

        // Act
        await viewModel.LogoutCommand.ExecuteAsync();

        // Assert
        Assert.Equal(1, eventCount);
        Assert.True(sessionClearedWhenEventRaised);
    }

    // ==========================================
    // LOGOUT AUDIT LOGGING
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_RequestsAuditLogging(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);

        // Act
        await context.ViewModel.LogoutCommand.ExecuteAsync();

        // Assert
        context.LogService.Verify(
            service => service.LogInfoAsync(
                "EMPLOYEES",
                LogActionType.LogLogout.ToString(),
                It.IsAny<string>(),
                1,
                It.IsAny<CancellationToken>()),
            Times.Once);

        Assert.False(context.Session.IsAuthenticated);
    }

    // ==========================================
    // REPEATED LOGOUT
    // ==========================================

    [Fact]
    public async Task LogoutCommand_CannotExecuteTwice()
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        int eventCount = 0;

        viewModel.LogoutSucceeded += (_, _) => eventCount++;

        // Act
        await viewModel.LogoutCommand.ExecuteAsync();
        await viewModel.LogoutCommand.ExecuteAsync();

        // Assert
        Assert.Equal(1, eventCount);

        Assert.False(context.Session.IsAuthenticated);

        Assert.False(
            viewModel.LogoutCommand.CanExecute(null));
    }

    // ==========================================
    // POS INTEGRATION AND SESSION LIFECYCLE
    // ==========================================

    [Fact]
    public void Constructor_RejectsMissingCashierViewModel()
    {
        var context = CreateContext(UserRole.Cashier);

        Assert.Throws<ArgumentNullException>(() =>
            new MainViewModel(
                context.AuthService,
                context.CustomersViewModel,
                null!,
                context.DrinksViewModel,
                context.LogsViewModel,
                context.ImportExportViewModel,
                context.SettingsViewModel));
    }

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task PosNavigation_ReusesViewModelAndPreservesPurchase(UserRole role)
    {
        var context = CreateContext(role);
        var pos = context.CashierViewModel;

        var drink = await LoadDrinkAsync(context);
        await SelectCustomerAsync(context);

        pos.AddToCartCommand.Execute(drink);
        var item = Assert.Single(pos.CartItems);
        var customer = pos.SelectedCustomer;
        var card = pos.SelectedCard;

        context.ViewModel.SelectedSection = NavigationSection.Customers;
        Assert.Same(context.CustomersViewModel, context.ViewModel.CurrentViewModel);

        context.ViewModel.SelectedSection = NavigationSection.Pos;
        await pos.EnsureLoadedAsync();

        Assert.Same(pos, context.ViewModel.CurrentViewModel);
        Assert.Same(item, Assert.Single(pos.CartItems));
        Assert.NotNull(customer);
        Assert.NotNull(card);
        Assert.Same(customer, pos.SelectedCustomer);
        Assert.Same(card, pos.SelectedCard);
        context.DrinkService.Verify(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PosInitialization_DoesNotLoadConcurrentlyOrRepeatSuccessfulLoad()
    {
        var context = CreateContext(UserRole.Cashier);
        var pos = context.CashierViewModel;
        var pending = new TaskCompletionSource<OperationResult<IReadOnlyList<Drink>>>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        context.DrinkService.Setup(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>())).Returns(pending.Task);

        Task first = pos.EnsureLoadedAsync();
        try
        {
            Assert.True(pos.IsBusy);
            Assert.True(context.ViewModel.IsOperationInProgress);
            Assert.False(context.ViewModel.IsNavigationEnabled);
            await pos.EnsureLoadedAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            pending.TrySetResult(OperationResult<IReadOnlyList<Drink>>.Success(
                Array.Empty<Drink>()));
            await first;
        }

        await pos.EnsureLoadedAsync();
        Assert.False(pos.IsBusy);
        Assert.True(context.ViewModel.IsNavigationEnabled);
        context.DrinkService.Verify(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PosInitialization_RetriesAfterCatalogFailure()
    {
        var context = CreateContext(UserRole.Cashier);
        var pos = context.CashierViewModel;

        context.DrinkService.Setup(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Failure("Catalog unavailable"));

        await pos.EnsureLoadedAsync();
        Assert.True(pos.HasError);

        var drink = await LoadDrinkAsync(context);
        Assert.Same(drink, Assert.Single(pos.AvailableDrinks));
        Assert.False(pos.HasError);
        context.DrinkService.Verify(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task PendingCheckout_BlocksNavigationLogoutAndWindowClosing(UserRole role)
    {
        var context = CreateContext(role);
        var shell = context.ViewModel;
        var pos = context.CashierViewModel;

        var drink = await LoadDrinkAsync(context);
        pos.AddToCartCommand.Execute(drink);

        var pending = new TaskCompletionSource<PurchaseResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        context.PurchaseService.Setup(service => service.ProcessPurchaseAsync(
            It.IsAny<PurchaseRequest>(), It.IsAny<CancellationToken>()))
            .Returns(pending.Task);

        Assert.True(pos.CheckoutCommand.CanExecute(null));
        Task checkout = pos.CheckoutCommand.ExecuteAsync();
        try
        {
            Assert.True(pos.IsBusy);
            Assert.True(shell.IsOperationInProgress);
            Assert.False(shell.IsNavigationEnabled);
            Assert.False(shell.CanCloseWindow);
            Assert.False(shell.LogoutCommand.CanExecute(null));
            Assert.False(shell.CanNavigate(NavigationSection.Customers));

            shell.SelectedSection = NavigationSection.Customers;
            await shell.LogoutCommand.ExecuteAsync();

            Assert.True(context.Session.IsAuthenticated);
            Assert.Equal(NavigationSection.Pos, shell.SelectedSection);
            Assert.Same(pos, shell.CurrentViewModel);
            Assert.False(pos.CheckoutCommand.CanExecute(null));
        }
        finally
        {
            pending.TrySetResult(PurchaseResult.Failure("Transaction rolled back"));
            await checkout;
        }

        Assert.Single(pos.CartItems);
        Assert.Null(pos.LastPurchaseResult);
        Assert.True(shell.IsNavigationEnabled);
        Assert.True(shell.CanCloseWindow);
        Assert.True(shell.LogoutCommand.CanExecute(null));
        Assert.True(pos.CheckoutCommand.CanExecute(null));
        context.PurchaseService.Verify(service => service.ProcessPurchaseAsync(
            It.IsAny<PurchaseRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_ClearsSessionSpecificPosState(UserRole role)
    {
        var context = CreateContext(role);
        var pos = context.CashierViewModel;

        var drink = await LoadDrinkAsync(context);
        await SelectCustomerAsync(context);
        pos.AddToCartCommand.Execute(drink);
        pos.UseBonuses = true;
        pos.PointsToRedeem = Math.Min(10, pos.MaxRedeemableBonuses);
        Assert.NotNull(pos.SelectedCard);
        Assert.NotNull(pos.SelectedCustomer);
        Assert.Single(pos.CartItems);

        await context.ViewModel.LogoutCommand.ExecuteAsync();

        Assert.False(context.Session.IsAuthenticated);
        Assert.Empty(pos.AvailableDrinks);
        Assert.Empty(pos.FilteredDrinks);
        Assert.Empty(pos.CartItems);
        Assert.Empty(pos.CardNumberQuery);
        Assert.Null(pos.SelectedCustomer);
        Assert.Null(pos.SelectedCard);
        Assert.False(pos.UseBonuses);
        Assert.Equal(0, pos.PointsToRedeem);
        Assert.Equal(0m, pos.FinalTotal);
        Assert.Null(pos.LastPurchaseResult);
        Assert.Null(pos.StatusMessage);
        Assert.Null(pos.ErrorMessage);
        Assert.False(pos.CheckoutCommand.CanExecute(null));

        await pos.EnsureLoadedAsync();
        context.DrinkService.Verify(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ==========================================
    // DRINK MANAGEMENT INTEGRATION
    // ==========================================

    [Fact]
    public void Constructor_RejectsMissingDrinksViewModel()
    {
        var context = CreateContext(UserRole.Manager);

        Assert.Throws<ArgumentNullException>(() =>
            new MainViewModel(
                context.AuthService,
                context.CustomersViewModel,
                context.CashierViewModel,
                null!,
                context.LogsViewModel,
                context.ImportExportViewModel,
                context.SettingsViewModel));
    }

    [Fact]
    public async Task Manager_DrinksNavigation_ReusesLoadedCatalog()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        var drink = new Drink("Cappuccino", 3.80m, "Coffee") { Id = 1 };

        context.DrinkService.Setup(service => service.GetAllDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(
                new[] { drink }));

        shell.SelectedSection = NavigationSection.Drinks;
        await context.DrinksViewModel.EnsureLoadedAsync();

        Assert.Same(context.DrinksViewModel, shell.CurrentViewModel);
        Assert.Equal(drink.Id, Assert.Single(context.DrinksViewModel.Drinks).Id);

        shell.SelectedSection = NavigationSection.Pos;
        shell.SelectedSection = NavigationSection.Drinks;

        await context.DrinksViewModel.EnsureLoadedAsync();

        Assert.Same(context.DrinksViewModel, shell.CurrentViewModel);
        context.DrinkService.Verify(service => service.GetAllDrinksAsync(
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Cashier_DrinksNavigation_DoesNotLoadManagerCatalog()
    {
        var context = CreateContext(UserRole.Cashier);
        context.ViewModel.SelectedSection = NavigationSection.Drinks;

        Assert.Equal(NavigationSection.Pos, context.ViewModel.SelectedSection);
        Assert.Same(context.CashierViewModel, context.ViewModel.CurrentViewModel);
        context.DrinkService.Verify(service => service.GetAllDrinksAsync(
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PendingDrinkCatalogLoad_BlocksNavigationLogoutAndClosing()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;

        var pending = new TaskCompletionSource<OperationResult<IReadOnlyList<Drink>>>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        context.DrinkService.Setup(service => service.GetAllDrinksAsync(
            It.IsAny<CancellationToken>())).Returns(pending.Task);

        Task loading = context.DrinksViewModel.EnsureLoadedAsync();

        try
        {
            Assert.True(context.DrinksViewModel.IsBusy);
            Assert.True(shell.IsOperationInProgress);
            Assert.False(shell.IsNavigationEnabled);
            Assert.False(shell.CanCloseWindow);
            Assert.False(shell.LogoutCommand.CanExecute(null));

            shell.SelectedSection = NavigationSection.Customers;
            await shell.LogoutCommand.ExecuteAsync();

            Assert.True(context.Session.IsAuthenticated);
            Assert.Equal(NavigationSection.Pos, shell.SelectedSection);
        }
        finally
        {
            pending.TrySetResult(OperationResult<IReadOnlyList<Drink>>.Success(
                Array.Empty<Drink>()));
            await loading;
        }

        Assert.False(context.DrinksViewModel.IsBusy);
        Assert.True(shell.IsNavigationEnabled);
        Assert.True(shell.CanCloseWindow);
        Assert.True(shell.LogoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task LogoutCommand_ClearsManagerDrinkCatalog()
    {
        var context = CreateContext(UserRole.Manager);
        var drink = new Drink("Tea", 2.80m, "Tea") { Id = 2 };

        context.DrinkService.Setup(service => service.GetAllDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(
                new[] { drink }));

        context.ViewModel.SelectedSection = NavigationSection.Drinks;
        await context.DrinksViewModel.EnsureLoadedAsync();

        context.DrinksViewModel.SelectedDrink =
            Assert.Single(context.DrinksViewModel.Drinks);

        await context.ViewModel.LogoutCommand.ExecuteAsync();

        Assert.False(context.Session.IsAuthenticated);
        Assert.Empty(context.DrinksViewModel.Drinks);
        Assert.Null(context.DrinksViewModel.SelectedDrink);
        Assert.False(context.DrinksViewModel.CanManageDrinks);
        Assert.Same(context.CashierViewModel, context.ViewModel.CurrentViewModel);
    }

    [Fact]
    public async Task ManagerDeactivatesDrink_RefreshesPosAndRemovesUnavailableCartLine()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        var pos = context.CashierViewModel;
        var original = await LoadDrinkAsync(context);

        pos.AddToCartCommand.Execute(original);
        Assert.Single(pos.CartItems);
        Assert.True(pos.CheckoutCommand.CanExecute(null));

        var inactive = new Drink(
            original.DrinkName, original.DrinkPrice, original.DrinkType,
            isActive: false)
        { Id = original.Id };

        context.DrinkService.SetupSequence(service => service.GetAllDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(
                new[] { original }))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(
                new[] { inactive }));

        context.DrinkService.Setup(service => service.SetActiveStatusAsync(
            original.Id, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult.Success());

        context.DrinkDialogService.Setup(service => service.Confirm(
            It.IsAny<string>(), It.IsAny<string>()))
            .Returns(true);

        shell.SelectedSection = NavigationSection.Drinks;
        await context.DrinksViewModel.EnsureLoadedAsync();

        context.DrinksViewModel.SelectedDrink =
            Assert.Single(context.DrinksViewModel.Drinks);

        Assert.True(context.DrinksViewModel.DeactivateDrinkCommand.CanExecute(null));
        await context.DrinksViewModel.DeactivateDrinkCommand.ExecuteAsync();

        context.DrinkService.Verify(service => service.SetActiveStatusAsync(
            original.Id, false, It.IsAny<CancellationToken>()), Times.Once);

        // The committed manager change invalidates the hidden POS catalog.
        Assert.Empty(pos.AvailableDrinks);
        Assert.Single(pos.CartItems);
        Assert.False(pos.CheckoutCommand.CanExecute(null));

        context.DrinkService.Verify(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()), Times.Once);

        context.DrinkService.Setup(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(
                Array.Empty<Drink>()));

        shell.SelectedSection = NavigationSection.Pos;
        await pos.EnsureLoadedAsync();

        Assert.Same(pos, shell.CurrentViewModel);
        Assert.Empty(pos.CartItems);
        Assert.Empty(pos.AvailableDrinks);
        Assert.Equal(0m, pos.FinalTotal);
        Assert.Equal(CoreResources.MsgPosCartCatalogUpdated, pos.StatusMessage);
        Assert.False(pos.CheckoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task PosCatalogRefresh_UpdatesDrinkDetailsButPreservesQuantityAndCustomer()
    {
        var context = CreateContext(UserRole.Manager);
        var pos = context.CashierViewModel;
        var original = await LoadDrinkAsync(context);
        await SelectCustomerAsync(context);

        var customer = pos.SelectedCustomer;
        var card = pos.SelectedCard;

        pos.AddToCartCommand.Execute(original);
        pos.AddToCartCommand.Execute(original);
        Assert.Equal(7.60m, pos.Subtotal);

        pos.InvalidateDrinkCatalog();

        Assert.False(pos.CheckoutCommand.CanExecute(null));
        Assert.Single(pos.CartItems);

        var updated = new Drink(
            "Large Cappuccino", 4.50m, "Specialty",
            drinkImageLink: "assets/images/drinks/cappuccino.png")
        {
            Id = original.Id
        };

        context.DrinkService.Setup(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(
                new[] { updated }));

        await pos.EnsureLoadedAsync();

        var line = Assert.Single(pos.CartItems);
        Assert.Same(updated, line.Drink);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(9m, line.Subtotal);
        Assert.Equal(9m, pos.Subtotal);
        Assert.Equal(9m, pos.FinalTotal);
        Assert.Same(customer, pos.SelectedCustomer);
        Assert.Same(card, pos.SelectedCard);
        Assert.Equal(CoreResources.MsgPosCartCatalogUpdated, pos.StatusMessage);
        Assert.True(pos.CheckoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task PosCatalogRefresh_UnchangedDrinkPreservesCartLine()
    {
        var context = CreateContext(UserRole.Manager);
        var pos = context.CashierViewModel;
        var drink = await LoadDrinkAsync(context);

        pos.AddToCartCommand.Execute(drink);
        var line = Assert.Single(pos.CartItems);

        pos.InvalidateDrinkCatalog();
        await pos.EnsureLoadedAsync();

        Assert.Same(line, Assert.Single(pos.CartItems));
        Assert.Null(pos.StatusMessage);
        Assert.True(pos.CheckoutCommand.CanExecute(null));
        context.DrinkService.Verify(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PosCatalogRefresh_FailureBlocksCheckoutUntilSuccessfulRetry(
        bool throwsException)
    {
        var context = CreateContext(UserRole.Manager);
        var pos = context.CashierViewModel;
        var drink = await LoadDrinkAsync(context);

        pos.AddToCartCommand.Execute(drink);
        var cartLine = Assert.Single(pos.CartItems);
        pos.InvalidateDrinkCatalog();

        var setup = context.DrinkService.Setup(service =>
            service.GetAvailableDrinksAsync(It.IsAny<CancellationToken>()));

        if (throwsException)
        {
            setup.ThrowsAsync(new InvalidOperationException("Catalog unavailable"));
        }
        else
        {
            setup.ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Failure(
                "Catalog unavailable"));
        }

        await pos.EnsureLoadedAsync();

        Assert.True(pos.HasError);
        Assert.Empty(pos.AvailableDrinks);
        Assert.Same(cartLine, Assert.Single(pos.CartItems));
        Assert.False(pos.CanCheckout);
        Assert.False(pos.CheckoutCommand.CanExecute(null));

        await pos.CheckoutCommand.ExecuteAsync();
        context.PurchaseService.Verify(service => service.ProcessPurchaseAsync(
            It.IsAny<PurchaseRequest>(), It.IsAny<CancellationToken>()), Times.Never);

        context.DrinkService.Setup(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(
                new[] { drink }));

        await pos.EnsureLoadedAsync();

        Assert.False(pos.HasError);
        Assert.Same(cartLine, Assert.Single(pos.CartItems));
        Assert.True(pos.CanCheckout);
        Assert.True(pos.CheckoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task CommittedCustomerChange_InvalidatesPosAndRefreshesExactCardOnReturn()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        var pos = context.CashierViewModel;
        var drink = await LoadDrinkAsync(context);
        await SelectCustomerAsync(context);
        pos.AddToCartCommand.Execute(drink);

        var customer = pos.SelectedCustomer!;
        var card = pos.SelectedCard!;
        var updated = new Customer(customer.CategoryId, customer.CustomerName,
            customer.BonusBalance, isActive: false) { Id = customer.Id };
        var customers = context.CustomersViewModel;
        shell.SelectedSection = NavigationSection.Customers;

        context.CustomerService.Setup(s => s.GetAllCustomersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(new[] { customer }));
        await customers.LoadAsync();
        customers.SelectedCustomer = Assert.Single(customers.Customers);
        await customers.PendingCardsTask.WaitAsync(TimeSpan.FromSeconds(5));

        context.CustomerDialogService.Setup(s => s.Confirm(
            CoreResources.DlgConfirmDeactivateCustomer, CoreResources.TitleConfirmation)).Returns(true);
        context.CustomerService.Setup(s => s.SetCustomerActiveStatusAsync(customer.Id, false,
            It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
        context.CustomerService.Setup(s => s.GetAllCustomersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(new[] { updated }));
        context.CustomerService.Setup(s => s.GetCustomerByCardAsync(card.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<Customer>.Success(updated));

        await customers.DeactivateCustomerCommand.ExecuteAsync();

        Assert.False(customers.HasError);
        Assert.False(pos.CheckoutCommand.CanExecute(null));
        Assert.Single(pos.CartItems);
        Assert.Same(customer, pos.SelectedCustomer);

        shell.SelectedSection = NavigationSection.Pos;
        await pos.EnsureLoadedAsync();

        Assert.Same(pos, shell.CurrentViewModel);
        Assert.Same(updated, pos.FoundCustomer);
        Assert.Same(card, pos.FoundCard);
        Assert.True(pos.HasRejectedCustomer);
        Assert.Null(pos.SelectedCustomer);
        Assert.Single(pos.CartItems);
        Assert.False(pos.CheckoutCommand.CanExecute(null));
        context.CustomerService.Verify(s => s.GetCustomerByCardAsync(card.Id,
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    private static async Task<Drink> LoadDrinkAsync(TestContext context)
    {
        var drink = new Drink("Cappuccino", 3.80m, "Coffee") { Id = 1 };
        context.DrinkService.Setup(service => service.GetAvailableDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(new[] { drink }));

        await context.CashierViewModel.EnsureLoadedAsync();
        Assert.Same(drink, Assert.Single(context.CashierViewModel.AvailableDrinks));
        return drink;
    }

    private static async Task SelectCustomerAsync(TestContext context, int bonusBalance = 300)
    {
        var customer = new Customer(1, "Anna Peterson", bonusBalance, isActive: true) { Id = 11 };
        var card = new LoyaltyCard(customer.Id, true) { Id = 101 };

        context.CustomerService.Setup(service => service.GetCustomerByCardAsync(
            card.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<Customer>.Success(customer));

        context.CustomerService.Setup(service => service.GetCustomerCardsAsync(
            customer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LoyaltyCard>>.Success(new[] { card }));

        context.CashierViewModel.CardNumberQuery = "101";
        await context.CashierViewModel.FindCustomerCommand.ExecuteAsync();
        Assert.Same(customer, context.CashierViewModel.SelectedCustomer);
        Assert.Same(card, context.CashierViewModel.SelectedCard);
    }

    // ==========================================
    // AUDIT LOG INTEGRATION
    // ==========================================

    [Fact]
    public void LogsImportExportAndSettingsViewTemplates_InitializeAndUseRealViewModelBindings()
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            Application? application = null;
            MainWindow? window = null;
            try
            {
                var context = CreateContext(UserRole.Manager);
                var vm = context.LogsViewModel;
                var entry = new LogEntry("EMPLOYEES", "LogLogin", "Signed in", employeeId: 1);
                context.LogService
    .Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
    .ReturnsAsync(OperationResult<IReadOnlyList<LogEntry>>.Success(new[] { entry }));

                context.ViewModel.SelectedSection = NavigationSection.Logs;
                vm.FromDate = new DateTime(2026, 1, 15);
                vm.SelectedLogType = "LogLogin";

                application = new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };

                // Load the same complete theme as the production App.xaml.
                application.Resources.MergedDictionaries.Add(
                    new ResourceDictionary
                    {
                        Source = new Uri(
                            "pack://application:,,,/CoffeeLoyalty.WPF;component/resources/CoffeeTheme.xaml",
                            UriKind.Absolute)
                    });

                // Resolve the actual shell DataTemplate, without showing a window.
                // Host the actual audit log view inside the application shell.
                window = new MainWindow(context.ViewModel)
                {
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    Opacity = 0
                };

                window.Show();
                window.UpdateLayout();

                Dispatcher.CurrentDispatcher.Invoke(
                    DispatcherPriority.ApplicationIdle,
                    new Action(() => { }));

                window.UpdateLayout();

                var view = Assert.IsType<LogsView>(
                    FindVisualChild<LogsView>(window));

                Assert.Same(vm, view.DataContext);

                var grid = Assert.IsType<DataGrid>(view.FindName("AuditLogsGrid"));
                var from = Assert.IsType<DatePicker>(view.FindName("FromDatePicker"));
                var to = Assert.IsType<DatePicker>(view.FindName("ToDatePicker"));
                var action = Assert.IsType<AuditActionFilterPicker>(view.FindName("ActionTypePicker"));
                var actionToggle = Assert.IsType<ToggleButton>(action.FindName("FilterToggle"));
                var actionPopup = Assert.IsType<Popup>(action.FindName("FilterPopup"));
                var apply = Assert.IsType<Button>(view.FindName("ApplyFilterButton"));
                var refresh = Assert.IsType<Button>(view.FindName("RefreshLogsButton"));
                var clear = Assert.IsType<Button>(view.FindName("ClearFiltersButton"));

                // Resolve bindings in the same STA dispatcher that created the controls.
                grid.GetBindingExpression(ItemsControl.ItemsSourceProperty)!.UpdateTarget();
                from.GetBindingExpression(DatePicker.SelectedDateProperty)!.UpdateTarget();
                to.GetBindingExpression(DatePicker.SelectedDateProperty)!.UpdateTarget();
                action.GetBindingExpression(AuditActionFilterPicker.ActionGroupsProperty)!.UpdateTarget();
                action.GetBindingExpression(AuditActionFilterPicker.SelectedFilterProperty)!.UpdateTarget();
                action.GetBindingExpression(AuditActionFilterPicker.AllActionsOptionProperty)!.UpdateTarget();
                apply.GetBindingExpression(Button.CommandProperty)!.UpdateTarget();
                refresh.GetBindingExpression(Button.CommandProperty)!.UpdateTarget();
                clear.GetBindingExpression(Button.CommandProperty)!.UpdateTarget();

                Assert.Same(vm.Logs, grid.ItemsSource);
                Assert.True(grid.IsReadOnly);
                Assert.False(grid.AutoGenerateColumns);
                Assert.False(grid.CanUserAddRows);
                Assert.False(grid.CanUserDeleteRows);
                Assert.Equal(new[]
                {
                    CoreResources.LblAuditLocalDateTime, CoreResources.LblActionType,
                    CoreResources.LblEmployee, CoreResources.LblObjectType,
                    CoreResources.LblObjectId, CoreResources.LblDescription
                }, grid.Columns.Select(column => Assert.IsType<string>(column.Header)).ToArray());
                Assert.Equal(vm.FromDate, from.SelectedDate);
                Assert.Null(to.SelectedDate);
                Assert.Same(vm.LogActionGroups, action.ActionGroups);
                Assert.Same(vm.AllActionsOption, action.AllActionsOption);
                var selectedAction = Assert.IsType<LogActionFilterOption>(action.SelectedFilter);
                Assert.Equal("LogLogin", selectedAction.ActionType);
                Assert.Equal("Signed in", selectedAction.DisplayName);
                Assert.Equal(CoreResources.LblActionType,
                    System.Windows.Automation.AutomationProperties.GetName(actionToggle));
                actionToggle.ApplyTemplate();
                window.UpdateLayout();
                var selectionPresenter = Assert.IsType<ContentPresenter>(
                    actionToggle.Template.FindName("SelectionPresenter", actionToggle));
                selectionPresenter.ApplyTemplate();
                Assert.Equal("Signed in", Assert.IsType<TextBlock>(
                    FindVisualChild<TextBlock>(selectionPresenter)).Text);
                Assert.Same(selectedAction.Presentation.Icon, Assert.IsType<System.Windows.Shapes.Path>(
                    FindVisualChild<System.Windows.Shapes.Path>(selectionPresenter)).Data);

                VerifyGroupedAuditPicker(vm, action, actionToggle, actionPopup, window);
                vm.SelectedLogType = "LogLogin";
                window.UpdateLayout();

                // Render a real persisted log row; both friendly labels must come from the raw values.
                vm.Logs.Clear();
                vm.Logs.Add(entry);

                // Inspect all six real column headers in their native DataGrid visual tree.
                var expectedHeaderIcons = new[]
                {
                    "CalendarDays", "ClipboardList", "UserRound", "Layers", "Hash", "FileText"
                };
                for (int i = 0; i < grid.Columns.Count; i++)
                {
                    var column = grid.Columns[i];
                    grid.ScrollIntoView(entry, column);
                    window.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(
                        DispatcherPriority.ApplicationIdle, new Action(() => { }));
                    window.UpdateLayout();
                    var header = Assert.IsType<DataGridColumnHeader>(
                        FindVisualChild<DataGridColumnHeader>(grid, item => ReferenceEquals(item.Column, column)));
                    var label = Assert.IsType<TextBlock>(
                        FindVisualChild<TextBlock>(header, item => item.Name == "HeaderLabel"));
                    Assert.Equal(column.Header, label.Text);
                    Assert.Equal(TextWrapping.NoWrap, label.TextWrapping);
                    Assert.Equal(TextTrimming.CharacterEllipsis, label.TextTrimming);
                    Assert.True(label.ActualWidth > 0);
                    Assert.Equal(i == 2 ? "Employee ID and current role" : column.Header, header.ToolTip);
                    var icon = Assert.IsAssignableFrom<FrameworkElement>(
                        FindVisualChild<FrameworkElement>(header, item => item.Name == "HeaderIcon"));
                    Assert.Same(window.FindResource("CoffeeTableHeaderIconStyle"), icon.Style);
                    Assert.Equal(expectedHeaderIcons[i], icon.GetType().GetProperty("Kind")!.GetValue(icon)?.ToString());
                    Assert.Equal(Visibility.Visible, icon.Visibility);
                    Assert.True(icon.ActualWidth > 0);
                }
                Assert.True(grid.Columns[0].MinWidth >= 184);
                Assert.True(grid.Columns[2].MinWidth >= 132);
                Assert.True(grid.Columns[4].MinWidth >= 114);

                var navigation = Assert.IsType<NavigationView>(FindVisualChild<NavigationView>(window));
                var roleBadge = Assert.IsType<Border>(navigation.FindName("CurrentRoleBadge"));
                var roleText = Assert.IsType<TextBlock>(navigation.FindName("CurrentRoleText"));
                var roleIcon = Assert.IsAssignableFrom<FrameworkElement>(navigation.FindName("CurrentRoleIcon"));
                Assert.Equal("UserRound", roleIcon.GetType().GetProperty("Kind")!.GetValue(roleIcon)?.ToString());
                Assert.Equal(context.ViewModel.CurrentRoleDisplay, roleText.Text);
                Assert.Equal(CoreResources.LblRole, roleBadge.ToolTip);
                Assert.Equal($"{CoreResources.LblRole}: {context.ViewModel.CurrentRoleDisplay}",
                    System.Windows.Automation.AutomationProperties.GetName(roleText));

                VerifyToolTipTheme(window, apply);

                grid.ScrollIntoView(entry, grid.Columns[1]);
                window.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(
                    DispatcherPriority.ApplicationIdle, new Action(() => { }));
                window.UpdateLayout();
                var actionCell = Assert.IsAssignableFrom<FrameworkElement>(grid.Columns[1].GetCellContent(entry));
                Assert.Equal("Signed in", Assert.IsType<TextBlock>(FindVisualChild<TextBlock>(actionCell)).Text);
                Assert.Same(selectedAction.Presentation.Icon, Assert.IsType<System.Windows.Shapes.Path>(
                    FindVisualChild<System.Windows.Shapes.Path>(actionCell)).Data);
                grid.ScrollIntoView(entry, grid.Columns[3]);
                window.UpdateLayout();
                var objectCell = Assert.IsAssignableFrom<FrameworkElement>(grid.Columns[3].GetCellContent(entry));
                Assert.Equal("Employee", Assert.IsType<TextBlock>(FindVisualChild<TextBlock>(objectCell)).Text);
                Assert.Equal("LogLogin", entry.ActionType);
                Assert.Equal("EMPLOYEES", entry.ObjectType);

                Assert.Same(vm.ApplyFilterCommand, apply.Command);
                Assert.Same(vm.LoadLogsCommand, refresh.Command);
                Assert.Same(vm.ClearFiltersCommand, clear.Command);

                to.SetCurrentValue(DatePicker.SelectedDateProperty, new DateTime(2026, 1, 14));
                to.GetBindingExpression(DatePicker.SelectedDateProperty)!.UpdateSource();
                Assert.Equal(new DateTime(2026, 1, 14), vm.ToDate);

                // The invalid range is handled by the ViewModel, not the view.
                // Validation completes synchronously without a service request.
                Assert.True(vm.LoadAsync().IsCompletedSuccessfully);
                var error = Assert.IsType<TextBlock>(view.FindName("LogErrorText"));
                error.GetBindingExpression(TextBlock.TextProperty)!.UpdateTarget();
                Assert.Equal(CoreResources.ValLogDateRangeInvalid, error.Text);
                Assert.Empty(vm.Logs);

                // WPF allows one Application instance per process; check all views in the same STA shell.
                VerifyCustomersViewTemplate(context, window);
                VerifyImportExportViewTemplate(context, window);
                VerifySettingsViewTemplate(context, window);
                VerifyDrinksHeaderTemplate(context, window);
                VerifySharedControlTemplates(window);
                VerifyWindowChromeAndMessageDialogs(window);
                VerifyVisualPolish(window);
                VerifyPosBonusPanel(window);
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                try
                {
                    window?.Close();
                    application?.Shutdown();
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
                catch (Exception exception)
                {
                    failure ??= ExceptionDispatchInfo.Capture(exception);
                }
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(45)), "STA view and control template check timed out.");
        failure?.Throw();
    }

    [Fact]
    public void Constructor_RejectsMissingLogsViewModel()
    {
        var context = CreateContext(UserRole.Manager);
        Assert.Throws<ArgumentNullException>(() =>
            new MainViewModel(context.AuthService, context.CustomersViewModel,
                context.CashierViewModel, context.DrinksViewModel, null!, context.ImportExportViewModel, context.SettingsViewModel));
    }

    [Fact]
    public async Task Manager_LogsNavigationLoadsAndRefreshesRealViewModel()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        var first = new LogEntry("EMPLOYEES", "LogLogin", "Signed in");
        var second = new LogEntry("CUSTOMERS", "LogCustomerRegistered", "Customer registered");
        context.LogService.SetupSequence(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LogEntry>>.Success(new[] { first }))
            .ReturnsAsync(OperationResult<IReadOnlyList<LogEntry>>.Success(new[] { second, first }));

        shell.SelectedSection = NavigationSection.Logs;
        await shell.PendingLogsLoadTask;
        Assert.Same(context.LogsViewModel, shell.CurrentViewModel);
        Assert.Same(first, Assert.Single(context.LogsViewModel.Logs));

        shell.SelectedSection = NavigationSection.Customers;
        shell.SelectedSection = NavigationSection.Logs;
        await shell.PendingLogsLoadTask;

        Assert.Same(context.LogsViewModel, shell.CurrentViewModel);
        Assert.Equal(new[] { second, first }, context.LogsViewModel.Logs.ToArray());
        context.LogService.Verify(service => service.GetAllAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Manager_LogsReentryPreservesFiltersAndReloadsMatchingRows()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        var row = new LogEntry("EMPLOYEES", "LogLogin", "Signed in");
        context.LogService.Setup(service => service.GetByActionTypeAsync("LogLogin", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LogEntry>>.Success(new[] { row }));

        shell.SelectedSection = NavigationSection.Logs;
        await shell.PendingLogsLoadTask;
        context.LogsViewModel.SelectedLogType = "LogLogin";
        context.LogsViewModel.FromDate = DateTime.Today.AddDays(-1);

        shell.SelectedSection = NavigationSection.Pos;
        shell.SelectedSection = NavigationSection.Logs;
        await shell.PendingLogsLoadTask;

        Assert.Equal("LogLogin", context.LogsViewModel.SelectedLogType);
        Assert.Equal(DateTime.Today.AddDays(-1), context.LogsViewModel.FromDate);
        Assert.Same(row, Assert.Single(context.LogsViewModel.Logs));
        context.LogService.Verify(service => service.GetByActionTypeAsync(
            "LogLogin", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Cashier_LogsNavigationDoesNotRequestAuditData()
    {
        var context = CreateContext(UserRole.Cashier);
        context.ViewModel.SelectedSection = NavigationSection.Logs;
        Assert.False(context.ViewModel.CanAccessLogs);
        Assert.Same(context.CashierViewModel, context.ViewModel.CurrentViewModel);
        Assert.Empty(context.LogsViewModel.Logs);
        context.LogService.Verify(service => service.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PendingLogsLoad_BlocksNavigationLogoutAndWindowClosing()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        var pending = new TaskCompletionSource<OperationResult<IReadOnlyList<LogEntry>>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.LogService.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(pending.Task);

        shell.SelectedSection = NavigationSection.Logs;
        try
        {
            Assert.True(context.LogsViewModel.IsBusy);
            Assert.True(shell.IsOperationInProgress);
            Assert.False(shell.IsNavigationEnabled);
            Assert.False(shell.CanCloseWindow);
            Assert.False(shell.LogoutCommand.CanExecute(null));
            shell.SelectedSection = NavigationSection.Pos;
            await shell.LogoutCommand.ExecuteAsync();
            Assert.Equal(NavigationSection.Logs, shell.SelectedSection);
            Assert.True(context.Session.IsAuthenticated);
        }
        finally
        {
            pending.TrySetResult(OperationResult<IReadOnlyList<LogEntry>>.Success(Array.Empty<LogEntry>()));
            await shell.PendingLogsLoadTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.False(shell.IsOperationInProgress);
        Assert.True(shell.IsNavigationEnabled);
        Assert.True(shell.CanCloseWindow);
        Assert.True(shell.LogoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task LogoutCommand_ClearsAuditRecordsAndFilters()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        var row = new LogEntry("System", "HistoricalAuditEvent", "Legacy record");
        context.LogService.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LogEntry>>.Success(new[] { row }));

        shell.SelectedSection = NavigationSection.Logs;
        await shell.PendingLogsLoadTask;
        Assert.Same(row, Assert.Single(context.LogsViewModel.Logs));
        context.LogsViewModel.SelectedLogType = row.ActionType;
        context.LogsViewModel.FromDate = DateTime.Today;
        await shell.LogoutCommand.ExecuteAsync();

        Assert.False(context.Session.IsAuthenticated);
        Assert.False(context.LogsViewModel.CanViewLogs);
        Assert.Empty(context.LogsViewModel.Logs);
        Assert.Empty(context.LogsViewModel.SelectedLogType);
        Assert.Null(context.LogsViewModel.FromDate);
        Assert.Empty(context.LogsViewModel.StatusMessage);
        Assert.DoesNotContain(context.LogsViewModel.AvailableLogTypes, option => option.ActionType == row.ActionType);
        Assert.Same(context.CashierViewModel, shell.CurrentViewModel);
    }

    // ==========================================
    // TEST CONTEXT
    // ==========================================

    // ==========================================
    // JSON TRANSFER INTEGRATION
    // ==========================================

    [Fact]
    public void Constructor_RejectsMissingImportExportViewModel()
    {
        var context = CreateContext(UserRole.Manager);
        Assert.Throws<ArgumentNullException>(() =>
            new MainViewModel(context.AuthService, context.CustomersViewModel,
                context.CashierViewModel, context.DrinksViewModel, context.LogsViewModel, null!, context.SettingsViewModel));
    }

    [Fact]
    public void Manager_ImportExportNavigationReusesViewModelAndSelectedPaths()
    {
        var context = CreateContext(UserRole.Manager);
        using var files = new TemporaryTransferFiles();
        var shell = context.ViewModel;
        var transfer = context.ImportExportViewModel;

        shell.SelectedSection = NavigationSection.ImportExport;
        Assert.Same(transfer, shell.CurrentViewModel);
        Assert.Equal(CoreResources.TitleImportExport, shell.ActiveSectionTitle);
        transfer.ExportFilePath = files.ExportPath;
        transfer.ImportFilePath = files.ImportPath;

        shell.SelectedSection = NavigationSection.Pos;
        shell.SelectedSection = NavigationSection.ImportExport;
        Assert.Same(transfer, shell.CurrentViewModel);
        Assert.Equal(files.ExportPath, transfer.ExportFilePath);
        Assert.Equal(files.ImportPath, transfer.ImportFilePath);
        context.TransferService.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Export")]
    [InlineData("Validate")]
    [InlineData("Import")]
    public async Task PendingTransferBlocksNavigationLogoutAndWindowClosing(string operation)
    {
        var context = CreateContext(UserRole.Manager);
        using var files = new TemporaryTransferFiles();
        var shell = context.ViewModel;
        var transfer = context.ImportExportViewModel;
        shell.SelectedSection = NavigationSection.ImportExport;
        transfer.ExportFilePath = files.ExportPath;
        transfer.ImportFilePath = files.ImportPath;

        var writes = new TaskCompletionSource<OperationResult<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var preview = new TaskCompletionSource<OperationResult<IReadOnlyList<string>>>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.TransferService.Setup(s => s.ExportToJsonAsync(files.ExportPath, It.IsAny<CancellationToken>())).Returns(writes.Task);
        context.TransferService.Setup(s => s.ImportFromJsonAsync(files.ImportPath, It.IsAny<CancellationToken>())).Returns(writes.Task);
        context.TransferService.Setup(s => s.ValidateImportAsync(files.ImportPath, It.IsAny<CancellationToken>())).Returns(preview.Task);
        Task running = operation switch
        {
            "Export" => transfer.ExportCommand.ExecuteAsync(),
            "Validate" => transfer.ValidateImportCommand.ExecuteAsync(),
            _ => transfer.ImportCommand.ExecuteAsync()
        };

        try
        {
            Assert.True(transfer.IsBusy);
            Assert.True(shell.IsOperationInProgress);
            Assert.False(shell.IsNavigationEnabled);
            Assert.False(shell.CanCloseWindow);
            Assert.False(shell.LogoutCommand.CanExecute(null));

            shell.SelectedSection = NavigationSection.Pos;
            await shell.LogoutCommand.ExecuteAsync();
            Assert.Equal(NavigationSection.ImportExport, shell.SelectedSection);
            Assert.True(context.Session.IsAuthenticated);
        }
        finally
        {
            writes.TrySetResult(OperationResult<int>.Success(0));
            preview.TrySetResult(OperationResult<IReadOnlyList<string>>.Success(Array.Empty<string>()));
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.False(shell.IsOperationInProgress);
        Assert.True(shell.IsNavigationEnabled);
        Assert.True(shell.CanCloseWindow);
        Assert.True(shell.LogoutCommand.CanExecute(null));
    }

    [Fact]
    public async Task LogoutClearsTransferPathsWarningsAndFeedback()
    {
        var context = CreateContext(UserRole.Manager);
        using var files = new TemporaryTransferFiles();
        var shell = context.ViewModel;
        var transfer = context.ImportExportViewModel;
        shell.SelectedSection = NavigationSection.ImportExport;
        transfer.ExportFilePath = files.ExportPath;
        transfer.ImportFilePath = files.ImportPath;
        context.TransferService.Setup(s => s.ValidateImportAsync(files.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<string>>.Success(new[] { CoreResources.WarningJsonImportIgnoredHistory }));
        await transfer.ValidateImportCommand.ExecuteAsync();
        Assert.True(transfer.HasWarning);

        await shell.LogoutCommand.ExecuteAsync();

        Assert.False(context.Session.IsAuthenticated);
        Assert.False(shell.CanAccessImportExport);
        Assert.False(transfer.CanImportExport);
        Assert.Null(transfer.ExportFilePath);
        Assert.Null(transfer.ImportFilePath);
        Assert.Empty(transfer.StatusMessage);
        Assert.Empty(transfer.WarningMessage);
        Assert.Empty(transfer.ResultSummary);
        Assert.Empty(transfer.ErrorMessage);
        Assert.Same(context.CashierViewModel, shell.CurrentViewModel);
    }

    [Fact]
    public async Task CommittedImportRefreshesBothCatalogsAndExactCardWithoutLosingCart()
    {
        var context = CreateContext(UserRole.Manager);
        using var files = new TemporaryTransferFiles();
        var shell = context.ViewModel;
        var transfer = context.ImportExportViewModel;
        var pos = context.CashierViewModel;
        var original = await LoadDrinkAsync(context);
        await SelectCustomerAsync(context);
        var card = pos.SelectedCard!;
        pos.AddToCartCommand.Execute(original);
        pos.AddToCartCommand.Execute(original);
        var cartLine = Assert.Single(pos.CartItems);

        context.DrinkService.Setup(s => s.GetAllDrinksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(new[] { original }));
        shell.SelectedSection = NavigationSection.Drinks;
        await context.DrinksViewModel.EnsureLoadedAsync();
        Assert.True(context.DrinksViewModel.IsCatalogLoaded);

        shell.SelectedSection = NavigationSection.ImportExport;
        transfer.ImportFilePath = files.ImportPath;
        context.TransferService.Setup(s => s.ImportFromJsonAsync(files.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<int>.Success(1));
        await transfer.ImportCommand.ExecuteAsync();

        Assert.Equal(CoreResources.MsgDataImported, transfer.StatusMessage);
        Assert.False(context.DrinksViewModel.IsCatalogLoaded);
        Assert.Empty(pos.AvailableDrinks);
        Assert.Same(cartLine, Assert.Single(pos.CartItems));
        Assert.False(pos.CheckoutCommand.CanExecute(null));
        context.DrinkService.Verify(s => s.GetAvailableDrinksAsync(It.IsAny<CancellationToken>()), Times.Once);
        context.DrinkService.Verify(s => s.GetAllDrinksAsync(It.IsAny<CancellationToken>()), Times.Once);

        var imported = new Drink("Imported tea", 3.10m, "Tea") { Id = 20 };
        var refreshedCatalog = new[] { original, imported };
        context.DrinkService.Setup(s => s.GetAllDrinksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(refreshedCatalog));
        context.DrinkService.Setup(s => s.GetAvailableDrinksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(refreshedCatalog));

        shell.SelectedSection = NavigationSection.Drinks;
        await context.DrinksViewModel.EnsureLoadedAsync();
        Assert.Contains(imported, context.DrinksViewModel.Drinks);

        shell.SelectedSection = NavigationSection.Pos;
        await pos.EnsureLoadedAsync();
        Assert.Contains(imported, pos.AvailableDrinks);
        Assert.Equal(2, Assert.Single(pos.CartItems).Quantity);
        Assert.Equal(card.Id, pos.SelectedCard?.Id);
        Assert.True(pos.CheckoutCommand.CanExecute(null));
        context.CustomerService.Verify(s => s.GetCustomerByCardAsync(card.Id, It.IsAny<CancellationToken>()), Times.Exactly(2));
        context.DrinkService.Verify(s => s.GetAvailableDrinksAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        context.DrinkService.Verify(s => s.GetAllDrinksAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData("Export")]
    [InlineData("Validate")]
    [InlineData("FailedImport")]
    [InlineData("EmptyImport")]
    public async Task TransferWithoutCommittedRecordsDoesNotInvalidateCatalogs(string operation)
    {
        var context = CreateContext(UserRole.Manager);
        using var files = new TemporaryTransferFiles();
        var shell = context.ViewModel;
        var transfer = context.ImportExportViewModel;
        var original = await LoadDrinkAsync(context);
        context.DrinkService.Setup(s => s.GetAllDrinksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(new[] { original }));
        shell.SelectedSection = NavigationSection.Drinks;
        await context.DrinksViewModel.EnsureLoadedAsync();
        shell.SelectedSection = NavigationSection.ImportExport;
        transfer.ExportFilePath = files.ExportPath;
        transfer.ImportFilePath = files.ImportPath;
        context.TransferService.Setup(s => s.ExportToJsonAsync(files.ExportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<int>.Success(5));
        context.TransferService.Setup(s => s.ValidateImportAsync(files.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<string>>.Success(Array.Empty<string>()));
        context.TransferService.Setup(s => s.ImportFromJsonAsync(files.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(operation == "FailedImport"
                ? OperationResult<int>.Failure(CoreResources.ErrorJsonImportPersistence, "IMPORT_PERSISTENCE_ERROR")
                : OperationResult<int>.Success(0));

        await (operation switch
        {
            "Export" => transfer.ExportCommand.ExecuteAsync(),
            "Validate" => transfer.ValidateImportCommand.ExecuteAsync(),
            _ => transfer.ImportCommand.ExecuteAsync()
        });

        Assert.True(context.DrinksViewModel.IsCatalogLoaded);
        Assert.Same(original, Assert.Single(context.CashierViewModel.AvailableDrinks));
        Assert.Equal(operation == "FailedImport", transfer.HasError);
    }

    private static void VerifyImportExportViewTemplate(TestContext context, MainWindow window)
    {
        using var files = new TemporaryTransferFiles();
        var vm = context.ImportExportViewModel;
        context.ViewModel.SelectedSection = NavigationSection.ImportExport;
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        window.UpdateLayout();

        var view = Assert.IsType<ImportExportView>(FindVisualChild<ImportExportView>(window));
        Assert.Same(vm, view.DataContext);

        var exportPath = Assert.IsType<TextBox>(view.FindName("ExportPathBox"));
        var importPath = Assert.IsType<TextBox>(view.FindName("ImportPathBox"));
        var export = Assert.IsType<Button>(view.FindName("ExportButton"));
        var validate = Assert.IsType<Button>(view.FindName("ValidateImportButton"));
        var import = Assert.IsType<Button>(view.FindName("ImportButton"));
        var browseExport = Assert.IsType<Button>(view.FindName("BrowseExportButton"));
        var browseImport = Assert.IsType<Button>(view.FindName("BrowseImportButton"));
        var feedback = Assert.IsType<Border>(view.FindName("TransferFeedbackPanel"));
        var progress = Assert.IsType<ProgressBar>(view.FindName("TransferProgress"));
        var status = Assert.IsType<TextBlock>(view.FindName("TransferStatusText"));
        var summary = Assert.IsType<TextBlock>(view.FindName("TransferSummaryText"));
        var warning = Assert.IsType<TextBlock>(view.FindName("TransferWarningText"));
        var error = Assert.IsType<TextBlock>(view.FindName("TransferErrorText"));

        foreach (var button in new[] { export, validate, import })
            button.GetBindingExpression(Button.CommandProperty)!.UpdateTarget();

        Assert.Same(vm.ExportCommand, export.Command);
        Assert.Same(vm.ValidateImportCommand, validate.Command);
        Assert.Same(vm.ImportCommand, import.Command);
        Assert.True(exportPath.IsReadOnly);
        Assert.True(importPath.IsReadOnly);
        Assert.True(exportPath.ActualWidth > 0);
        Assert.True(importPath.ActualWidth > 0);
        Assert.True(browseExport.IsEnabled);
        Assert.True(browseImport.IsEnabled);
        Assert.False(export.IsEnabled);
        Assert.False(validate.IsEnabled);
        Assert.False(import.IsEnabled);
        Assert.Equal(Visibility.Collapsed, feedback.Visibility);

        // The standard file dialogs assign these same path properties on successful selection.
        vm.ExportFilePath = files.ExportPath;
        vm.ImportFilePath = files.ImportPath;
        exportPath.GetBindingExpression(TextBox.TextProperty)!.UpdateTarget();
        importPath.GetBindingExpression(TextBox.TextProperty)!.UpdateTarget();
        Assert.Equal(files.ExportPath, exportPath.Text);
        Assert.Equal(files.ImportPath, importPath.Text);
        Assert.True(export.IsEnabled);
        Assert.True(validate.IsEnabled);
        Assert.True(import.IsEnabled);

        context.TransferService.Setup(s => s.ValidateImportAsync(files.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<string>>.Success(new[] { CoreResources.WarningJsonImportIgnoredHistory }));
        Assert.True(vm.ValidateImportCommand.ExecuteAsync().IsCompletedSuccessfully);
        warning.GetBindingExpression(TextBlock.TextProperty)!.UpdateTarget();
        status.GetBindingExpression(TextBlock.TextProperty)!.UpdateTarget();
        Assert.Equal(CoreResources.WarningJsonImportIgnoredHistory, warning.Text);
        Assert.Equal(CoreResources.MsgJsonValidationSucceeded, status.Text);
        Assert.Equal(Visibility.Visible, feedback.Visibility);
        Assert.Equal(Visibility.Visible, warning.Visibility);

        var completion = new TaskCompletionSource<OperationResult<int>>();
        context.TransferService.Setup(s => s.ExportToJsonAsync(files.ExportPath, It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        var running = vm.ExportCommand.ExecuteAsync();
        try
        {
            progress.GetBindingExpression(ProgressBar.IsIndeterminateProperty)!.UpdateTarget();
            progress.GetBindingExpression(UIElement.VisibilityProperty)!.UpdateTarget();
            window.UpdateLayout();
            Assert.Equal(Visibility.Visible, progress.Visibility);
            Assert.True(progress.IsIndeterminate);
            Assert.False(browseExport.IsEnabled);
            Assert.False(browseImport.IsEnabled);
            Assert.False(import.IsEnabled);
            Assert.False(context.ViewModel.CanCloseWindow);
        }
        finally
        {
            completion.TrySetResult(OperationResult<int>.Success(3));
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        }
        Assert.True(running.IsCompletedSuccessfully);
        Assert.True(browseExport.IsEnabled);
        status.GetBindingExpression(TextBlock.TextProperty)!.UpdateTarget();
        summary.GetBindingExpression(TextBlock.TextProperty)!.UpdateTarget();
        Assert.Equal(CoreResources.MsgDataExported, status.Text);
        Assert.Equal(string.Format(CoreResources.MsgJsonRecordsExported, 3), summary.Text);
        Assert.False(vm.HasWarning);

        vm.ImportFilePath = Path.Combine(files.DirectoryPath, "missing.json");
        Assert.True(vm.ImportCommand.ExecuteAsync().IsCompletedSuccessfully);
        error.GetBindingExpression(TextBlock.TextProperty)!.UpdateTarget();
        Assert.Equal(CoreResources.ErrorJsonFileNotFound, error.Text);
        Assert.True(vm.HasError);
        Assert.Equal(Visibility.Collapsed, progress.Visibility);
    }

    // ==========================================
    // READ-ONLY SETTINGS INTEGRATION
    // ==========================================

    [Fact]
    public void Constructor_RejectsMissingSettingsViewModel()
    {
        var context = CreateContext(UserRole.Manager);
        Assert.Throws<ArgumentNullException>(() =>
            new MainViewModel(context.AuthService, context.CustomersViewModel,
                context.CashierViewModel, context.DrinksViewModel, context.LogsViewModel,
                context.ImportExportViewModel, null!));
    }

    [Fact]
    public void Manager_SettingsNavigationReusesViewModelAndRefreshesSessionDetails()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        var settings = context.SettingsViewModel;
        var notifications = new List<string?>();
        settings.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        shell.SelectedSection = NavigationSection.Settings;
        Assert.Same(settings, shell.CurrentViewModel);
        Assert.Equal(CoreResources.TitleSettings, shell.ActiveSectionTitle);
        Assert.Contains(settings.SessionDetails, row => row.Value == "test_employee");

        shell.SelectedSection = NavigationSection.Pos;
        notifications.Clear();
        shell.SelectedSection = NavigationSection.Settings;

        Assert.Same(settings, shell.CurrentViewModel);
        Assert.Contains(nameof(SettingsViewModel.SessionDetails), notifications);
        Assert.Contains(nameof(SettingsViewModel.LoyaltyDetails), notifications);
    }

    [Fact]
    public async Task LogoutFromSettings_ClearsSessionInformationAndReturnsToPos()
    {
        var context = CreateContext(UserRole.Manager);
        var shell = context.ViewModel;
        shell.SelectedSection = NavigationSection.Settings;
        Assert.NotEmpty(context.SettingsViewModel.SessionDetails);

        await shell.LogoutCommand.ExecuteAsync();

        Assert.Equal(NavigationSection.Pos, shell.SelectedSection);
        Assert.Same(context.CashierViewModel, shell.CurrentViewModel);
        Assert.False(shell.CanAccessSettings);
        Assert.False(context.SettingsViewModel.CanViewSettings);
        Assert.Empty(context.SettingsViewModel.SessionDetails);
        Assert.Empty(context.SettingsViewModel.ApplicationDetails);
        Assert.Empty(context.SettingsViewModel.LoyaltyDetails);
    }

    private static void VerifyDrinksHeaderTemplate(TestContext context, MainWindow window)
    {
        context.ViewModel.SelectedSection = NavigationSection.Drinks;
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        window.UpdateLayout();
        var view = Assert.IsType<DrinksView>(FindVisualChild<DrinksView>(window));
        var grid = Assert.IsType<DataGrid>(FindVisualChild<DataGrid>(view));
        Assert.Equal(new[] { "Coffee", "Layers", "Euro", "CircleCheck" },
            grid.Columns.Select(column => column.HeaderStyle.Setters.OfType<Setter>()
                .Single(setter => setter.Property == FrameworkElement.TagProperty).Value.ToString()).ToArray());
        var heading = Assert.IsType<AccentTitle>(FindVisualChild<AccentTitle>(view));
        Assert.Equal(CoreResources.TitleDrinkMenu, heading.Title);
        Assert.Equal("Drink ", Assert.IsType<System.Windows.Documents.Run>(heading.Inlines.FirstInline).Text);
        Assert.Equal("menu", Assert.IsType<System.Windows.Documents.Run>(heading.Inlines.LastInline).Text);
    }

    private static void VerifySettingsViewTemplate(TestContext context, MainWindow window)
    {
        var vm = context.SettingsViewModel;
        context.ViewModel.SelectedSection = NavigationSection.Settings;
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        window.UpdateLayout();

        var view = Assert.IsType<SettingsView>(FindVisualChild<SettingsView>(window));
        Assert.Same(vm, view.DataContext);

        foreach (var (name, expected) in new (string Name, IReadOnlyList<SettingsInfoRow> Expected)[]
        {
            ("SessionInfoList", vm.SessionDetails),
            ("ApplicationInfoList", vm.ApplicationDetails)
        })
        {
            var list = Assert.IsType<ItemsControl>(view.FindName(name));
            list.GetBindingExpression(ItemsControl.ItemsSourceProperty)!.UpdateTarget();
            Assert.Equal<SettingsInfoRow>(expected, list.Items.Cast<SettingsInfoRow>());
            Assert.True(list.IsVisible);
            Assert.True(list.ActualWidth > 0);
        }

        var rules = Assert.IsType<ItemsControl>(view.FindName("LoyaltyInfoList"));
        rules.GetBindingExpression(ItemsControl.ItemsSourceProperty)!.UpdateTarget();
        Assert.Equal<SettingsBonusRule>(vm.LoyaltyDetails, rules.Items.Cast<SettingsBonusRule>());
        var tiers = Assert.IsType<ItemsControl>(view.FindName("PlannedTiersList"));
        tiers.GetBindingExpression(ItemsControl.ItemsSourceProperty)!.UpdateTarget();
        Assert.Equal<SettingsPlannedTier>(vm.PlannedTiers, tiers.Items.Cast<SettingsPlannedTier>());

        var heading = Assert.IsType<AccentTitle>(FindVisualChild<AccentTitle>(view));
        Assert.Equal(CoreResources.TitleSettings, heading.Title);
        var accent = Assert.IsType<System.Windows.Documents.Run>(heading.Inlines.LastInline);
        Assert.Equal(FontStyles.Italic, accent.FontStyle);
        Assert.Equal(FontWeights.SemiBold, accent.FontWeight);
        Assert.Same(window.FindResource("HeadingAccentBrush"), accent.Foreground);
        Assert.True(new System.Windows.Media.Typeface(accent.FontFamily, accent.FontStyle,
            accent.FontWeight, accent.FontStretch).TryGetGlyphTypeface(out var typeface));
        Assert.Contains(typeface!.FamilyNames.Values, family => family.Contains("Cormorant", StringComparison.OrdinalIgnoreCase));

        Assert.Null(FindVisualChild<TextBox>(view));
        Assert.Null(FindVisualChild<PasswordBox>(view));
    }

    private static void VerifyGroupedAuditPicker(LogsViewModel vm, AuditActionFilterPicker picker,
        ToggleButton toggle, Popup popup, Window window)
    {
        Assert.False(popup.StaysOpen);
        // Keep the popup open deterministically in the invisible STA test host;
        // the production control dismisses it on outside clicks.
        popup.SetCurrentValue(Popup.StaysOpenProperty, true);
        void LayoutPopup()
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(
                DispatcherPriority.ApplicationIdle, new Action(() => { }));
            Assert.IsAssignableFrom<FrameworkElement>(popup.Child).UpdateLayout();
        }
        void Open()
        {
            toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            LayoutPopup();
            Assert.True(popup.IsOpen);
        }
        Expander DrinksGroup() => Assert.IsType<Expander>(
            FindVisualChild<Expander>(popup.Child, value =>
                value.DataContext is LogActionFilterGroup group &&
                group.Display.Category == AuditActionCategory.Drinks));
        Button Option(DependencyObject root, Func<LogActionFilterOption, bool> predicate) =>
            Assert.IsType<Button>(FindVisualChild<Button>(root,
                button => button.Tag is LogActionFilterOption option && predicate(option)));

        try
        {
            Open();
            var groupList = Assert.IsType<ItemsControl>(picker.FindName("GroupList"));
            Assert.Same(vm.LogActionGroups, groupList.ItemsSource);
            var drinks = DrinksGroup();
            Assert.False(drinks.IsExpanded);
            drinks.ApplyTemplate();
            var headerToggle = Assert.IsType<ToggleButton>(drinks.Template.FindName("HeaderSite", drinks));
            headerToggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            LayoutPopup();
            Assert.True(drinks.IsExpanded);
            // Expanding a group is not selecting a filter.
            Assert.Equal("LogLogin", vm.SelectedLogType);
            var errorsLabel = Assert.IsType<TextBlock>(FindVisualChild<TextBlock>(drinks,
                label => label.Name == "GroupErrorsLabel"));
            Assert.Equal("Errors", errorsLabel.Text);
            Assert.Equal(Visibility.Visible, errorsLabel.Visibility);
            Option(drinks, option => option.Category == AuditActionCategory.Drinks)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(popup.IsOpen);
            Assert.Equal(AuditActionCategory.Drinks, vm.SelectedCategory);
            Assert.Empty(vm.SelectedLogType);
            Assert.Equal("All drink actions", picker.SelectedFilter?.DisplayName);

            Open();
            drinks = DrinksGroup();
            drinks.IsExpanded = true;
            LayoutPopup();
            Option(drinks, option => option.ActionType == "AddDrinkFailed")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(popup.IsOpen);
            Assert.Equal("AddDrinkFailed", vm.SelectedLogType);
            Assert.Null(vm.SelectedCategory);
            Assert.True(picker.SelectedFilter!.Presentation.IsError);

            Open();
            var all = Assert.IsType<Button>(picker.FindName("AllActionsButton"));
            all.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(popup.IsOpen);
            Assert.Same(vm.AllActionsOption, vm.SelectedFilter);
        }
        finally
        {
            toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
            popup.SetCurrentValue(Popup.IsOpenProperty, false);
            popup.SetCurrentValue(Popup.StaysOpenProperty, false);
        }
    }

    private static void VerifyTierBadge(FrameworkElement host, string expectedName)
    {
        var badge = Assert.IsType<Border>(FindVisualChild<Border>(host, b => b.Name == "TierBadge"));
        var label = Assert.IsType<TextBlock>(FindVisualChild<TextBlock>(badge, t => t.Name == "TierText"));
        Assert.Same(host.FindResource("LoyaltyTierBadgeStyle"), badge.Style);
        Assert.Equal(expectedName, label.Text);
        Assert.Equal(expectedName, badge.ToolTip);
        Assert.Equal(TextTrimming.CharacterEllipsis, label.TextTrimming);
    }

    private static void VerifyCustomersViewTemplate(TestContext context, Window window)
    {
        var vm = context.CustomersViewModel;
        var active = new Customer(1, "Selected customer", 40, isActive: true) { Id = 11 };
        var inactive = new Customer(2, "Inactive customer", 0, isActive: false) { Id = 12 };
        var card = new LoyaltyCard(11, true) { Id = 101 };
        var blocked = new LoyaltyCard(11, false) { Id = 102 };
        var manyCards = new[] { card, blocked }.Concat(Enumerable.Range(103, 8)
            .Select(id => new LoyaltyCard(11, true) { Id = id })).ToArray();
        context.CustomerService.Setup(s => s.GetAllCustomersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(new[] { active, inactive }));
        context.CustomerService.Setup(s => s.GetCustomerCardsAsync(11, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LoyaltyCard>>.Success(manyCards));
        context.CustomerService.SetupSequence(s => s.GetCustomerCardsAsync(12, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LoyaltyCard>>.Failure("private error", "ACCESS_DENIED"))
            .ReturnsAsync(OperationResult<IReadOnlyList<LoyaltyCard>>.Success(Array.Empty<LoyaltyCard>()));

        context.ViewModel.SelectedSection = NavigationSection.Customers;
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(
            DispatcherPriority.ApplicationIdle, new Action(() => { }));
        window.UpdateLayout();
        var view = Assert.IsType<CustomersView>(FindVisualChild<CustomersView>(window));
        Assert.Same(vm, view.DataContext);

        // Synchronous mock results make the real selection and command bindings deterministic.
        Assert.True(vm.LoadAsync().IsCompletedSuccessfully);
        var customers = Assert.IsType<DataGrid>(view.FindName("CustomersGrid"));
        var cards = Assert.IsType<DataGrid>(view.FindName("CardsGrid"));
        var host = Assert.IsType<Grid>(view.FindName("CustomerDetailsHost"));
        var detailsScroll = Assert.IsType<ScrollViewer>(view.FindName("CustomerDetailsScroll"));
        var cardsFrame = Assert.IsType<RoundedClipBorder>(view.FindName("CardsTableFrame"));
        var cardActions = Assert.IsType<StackPanel>(view.FindName("CustomerCardActions"));
        var bonus = Assert.IsType<TextBlock>(view.FindName("CustomerBonusValue"));
        var edit = Assert.IsType<Button>(view.FindName("EditCustomerButton"));
        var customerStatus = Assert.IsType<Button>(view.FindName("CustomerStatusButton"));
        var issue = Assert.IsType<Button>(view.FindName("IssueCardButton"));
        var cardStatus = Assert.IsType<Button>(view.FindName("CardStatusButton"));
        var retry = Assert.IsType<Button>(view.FindName("RetryCardsButton"));
        var loading = Assert.IsType<TextBlock>(view.FindName("CardsLoadingMessage"));
        var empty = Assert.IsType<TextBlock>(view.FindName("EmptyCardsMessage"));
        var error = Assert.IsType<TextBlock>(view.FindName("CardsErrorText"));
        Assert.Null(view.FindName("LoadCardsButton"));

        customers.GetBindingExpression(ItemsControl.ItemsSourceProperty)!.UpdateTarget();
        customers.SelectedItem = active;
        customers.GetBindingExpression(Selector.SelectedItemProperty)!.UpdateSource();
        Assert.True(vm.PendingCardsTask.IsCompletedSuccessfully);
        window.UpdateLayout();
        Assert.Same(active, vm.SelectedCustomer);
        Assert.Equal(manyCards.Length, vm.SelectedCustomerCards.Count);
        Assert.Same(vm.SelectedCustomerCards, cards.ItemsSource);
        Assert.Equal("40", bonus.Text);
        Assert.Same(vm.EditCustomerCommand, edit.Command);
        Assert.Same(vm.DeactivateCustomerCommand, customerStatus.Command);
        Assert.Equal(CoreResources.BtnDeactivateCustomer,
            System.Windows.Automation.AutomationProperties.GetName(customerStatus));
        Assert.Same(vm.IssueCardCommand, issue.Command);
        Assert.True(issue.IsEnabled);
        Assert.Equal(Visibility.Collapsed, cardStatus.Visibility);
        Assert.Equal(Visibility.Collapsed, empty.Visibility);
        Assert.Equal(Visibility.Collapsed, loading.Visibility);
        Assert.Equal(Visibility.Collapsed, retry.Visibility);

        void VerifyIcon(FrameworkElement element, string name, string kind)
        {
            var icon = Assert.IsAssignableFrom<FrameworkElement>(
                FindVisualChild<FrameworkElement>(element, item => item.Name == name));
            Assert.Equal(kind, icon.GetType().GetProperty("Kind")!.GetValue(icon)?.ToString());
        }
        void VerifyHeaders(DataGrid grid, object item, string[] icons)
        {
            for (int i = 0; i < grid.Columns.Count; i++)
            {
                var column = grid.Columns[i];
                grid.ScrollIntoView(item, column);
                window.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(
                    DispatcherPriority.ApplicationIdle, new Action(() => { }));
                window.UpdateLayout();
                var header = Assert.IsType<DataGridColumnHeader>(
                    FindVisualChild<DataGridColumnHeader>(grid, value => ReferenceEquals(value.Column, column)));
                VerifyIcon(header, "HeaderIcon", icons[i]);
                var label = Assert.IsType<TextBlock>(
                    FindVisualChild<TextBlock>(header, value => value.Name == "HeaderLabel"));
                Assert.Equal(column.Header, label.Text);
                Assert.Equal(TextWrapping.NoWrap, label.TextWrapping);
            }
        }

        VerifyHeaders(customers, active, new[] { "UserRound", "Layers", "Gift", "CircleCheck" });
        var tierColumn = Assert.IsType<DataGridTemplateColumn>(customers.Columns[1]);
        Assert.Equal("Loyalty tier", tierColumn.Header);
        customers.ScrollIntoView(active, tierColumn);
        window.UpdateLayout();
        var tierCell = Assert.IsAssignableFrom<FrameworkElement>(tierColumn.GetCellContent(active));
        var detailsTier = Assert.IsType<ContentControl>(view.FindName("CustomerTierBadge"));
        VerifyTierBadge(tierCell, "Gold");
        VerifyTierBadge(detailsTier, "Gold");
        var medal = Assert.IsType<System.Windows.Shapes.Path>(
            FindVisualChild<System.Windows.Shapes.Path>(detailsTier, item => item.Name == "TierMedal"));
        Assert.Equal(Visibility.Visible, medal.Visibility);
        Assert.Equal(2, Grid.GetColumn(detailsTier));
        Assert.Equal(Visibility.Visible, Assert.IsType<System.Windows.Shapes.Ellipse>(
            FindVisualChild<System.Windows.Shapes.Ellipse>(tierCell, item => item.Name == "TierDot")).Visibility);

        VerifyHeaders(cards, card, new[] { "Hash", "CircleCheck" });
        Assert.InRange(cards.MinHeight, 144.0, 200.0);
        Assert.InRange(cards.MaxHeight, cards.MinHeight, 340.0);
        Assert.Equal(4.0, cardsFrame.Padding.Bottom);
        Assert.Equal(ScrollBarVisibility.Auto, ScrollViewer.GetVerticalScrollBarVisibility(cards));
        Assert.False(detailsScroll.IsAncestorOf(cardActions));
        Assert.True(cardActions.IsAncestorOf(cardStatus));
        Assert.True(cards.ActualHeight >= cards.MinHeight - 1);
        Assert.True(edit.ActualWidth > 0);
        Assert.InRange(Math.Abs(edit.ActualWidth - customerStatus.ActualWidth), 0.0, 1.0);
        VerifyIcon(edit, "ActionIcon", "Pencil");
        VerifyIcon(customerStatus, "ActionIcon", "Ban");
        VerifyIcon(issue, "ActionIcon", "Plus");

        cards.SelectedItem = card;
        cards.GetBindingExpression(Selector.SelectedItemProperty)!.UpdateSource();
        window.UpdateLayout();
        Assert.Same(card, vm.SelectedCard);
        Assert.Equal(Visibility.Visible, cardStatus.Visibility);
        Assert.Same(vm.BlockCardCommand, cardStatus.Command);
        VerifyIcon(cardStatus, "ActionIcon", "Ban");

        cards.SelectedItem = blocked;
        cards.GetBindingExpression(Selector.SelectedItemProperty)!.UpdateSource();
        window.UpdateLayout();
        Assert.Same(blocked, vm.SelectedCard);
        Assert.Same(vm.ActivateCardCommand, cardStatus.Command);
        VerifyIcon(cardStatus, "ActionIcon", "CircleCheck");

        // The card list scrolls independently; a reduced window must not clip
        // the action button below the details viewport.
        var normalHeight = window.Height;
        try
        {
            window.Height = window.MinHeight;
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(
                DispatcherPriority.ApplicationIdle, new Action(() => { }));
            window.UpdateLayout();
            Assert.InRange(cards.MaxHeight, 144.0, 340.0);
            var cardScroll = Assert.IsType<ScrollViewer>(FindVisualChild<ScrollViewer>(cards));
            Assert.True(cardScroll.ScrollableHeight > 0);
            Assert.True(cardStatus.ActualHeight > 0);
            var buttonBottom = cardStatus.TranslatePoint(
                new Point(0, cardStatus.ActualHeight), host).Y;
            Assert.InRange(buttonBottom, cardStatus.ActualHeight, host.ActualHeight + 1);
            Assert.Same(vm.ActivateCardCommand, cardStatus.Command);
        }
        finally
        {
            window.Height = normalHeight;
            window.UpdateLayout();
        }

        customers.SelectedItem = inactive;
        customers.GetBindingExpression(Selector.SelectedItemProperty)!.UpdateSource();
        Assert.True(vm.PendingCardsTask.IsCompletedSuccessfully);
        window.UpdateLayout();
        Assert.Same(inactive, vm.SelectedCustomer);
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        window.UpdateLayout();
        VerifyTierBadge(detailsTier, CoreResources.StatusUnavailable);
        Assert.Equal(Visibility.Collapsed, Assert.IsType<System.Windows.Shapes.Path>(
            FindVisualChild<System.Windows.Shapes.Path>(detailsTier, item => item.Name == "TierMedal")).Visibility);
        Assert.Empty(vm.SelectedCustomerCards);
        Assert.Null(vm.SelectedCard);
        Assert.Same(vm.ActivateCustomerCommand, customerStatus.Command);
        Assert.False(issue.IsEnabled);
        Assert.Equal(Visibility.Collapsed, cardStatus.Visibility);
        Assert.Equal(Visibility.Visible, error.Visibility);
        Assert.Equal(CoreResources.ErrorCustomerAccessDenied, error.Text);
        Assert.Equal(Visibility.Visible, retry.Visibility);
        Assert.Same(vm.LoadCardsCommand, retry.Command);

        Assert.True(vm.LoadCardsCommand.ExecuteAsync().IsCompletedSuccessfully);
        window.UpdateLayout();
        Assert.Equal(Visibility.Collapsed, retry.Visibility);
        Assert.Equal(Visibility.Collapsed, error.Visibility);
        Assert.Equal(Visibility.Visible, empty.Visibility);
    }

    private static void VerifyToolTipTheme(Window owner, FrameworkElement target)
    {
        var message = string.Join(" ", Enumerable.Repeat(
            "Audit action description and exact historical event name.", 8));
        var toolTip = new ToolTip
        {
            PlacementTarget = target,
            Content = message,
            Opacity = 0
        };

        try
        {
            // Use a real native ToolTip without assigning Style: the app-wide implicit
            // resource is the same one used by ToolTipService's generated tooltips.
            toolTip.IsOpen = true;
            Dispatcher.CurrentDispatcher.Invoke(
                DispatcherPriority.ApplicationIdle, new Action(() => { }));
            toolTip.ApplyTemplate();
            toolTip.UpdateLayout();

            var implicitStyle = Assert.IsType<Style>(toolTip.Style);
            Assert.Same(owner.FindResource("CoffeeToolTipStyle"), implicitStyle.BasedOn);
            var border = Assert.IsType<Border>(toolTip.Template.FindName("ToolTipChrome", toolTip));
            Assert.Equal(new CornerRadius(7), border.CornerRadius);
            Assert.Equal(new Thickness(10, 7, 10, 7), border.Padding);
            Assert.Same(owner.FindResource("EspressoBrush"), border.Background);
            Assert.Same(owner.FindResource("MilkBrush"), toolTip.Foreground);
            Assert.Equal(340.0, toolTip.MaxWidth);
            var text = Assert.IsType<TextBlock>(FindVisualChild<TextBlock>(toolTip));
            Assert.Equal(message, text.Text);
            Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
            Assert.True(text.ActualHeight > text.FontSize * 2);
            Assert.InRange(toolTip.ActualWidth, 1, 341);

            // Complex content must not get replaced by a ToString-only text template.
            var custom = new TextBlock { Text = "Custom tooltip content" };
            toolTip.Content = custom;
            toolTip.UpdateLayout();
            Assert.Same(custom, FindVisualChild<TextBlock>(toolTip, item => ReferenceEquals(item, custom)));
        }
        finally
        {
            toolTip.IsOpen = false;
        }
    }

    private static void VerifySharedControlTemplates(Window owner)
    {
        // Use the real WPF controls under the production theme in the same STA.
        // Do not create a second Application instance.
        var text = new TextBox { Height = 38, Text = "Coffee" };
        var compactText = new TextBox
        {
            Style = (Style)owner.FindResource("CoffeeEmbeddedTextBoxStyle"),
            Height = 36,
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 14,
            Text = "Coffee 3.50"
        };
        var password = new PasswordBox { Height = 38, Password = "test-only" };
        var date = new DatePicker { Height = 38, SelectedDateFormat = DatePickerFormat.Short };
        var calendar = new Calendar { DisplayDate = new DateTime(2026, 1, 15) };
        var combo = new ComboBox
        {
            Height = 38,
            IsEditable = true,
            IsTextSearchEnabled = false,
            ItemsSource = new[] { "Coffee", "Tea" }
        };
        var scroll = new ScrollViewer
        {
            Width = 160,
            Height = 80,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            Content = new Border { Width = 400, Height = 250 }
        };

        var overlayContent = new Border { Height = 50 };
        var overlay = new ScrollViewer
        {
            Style = (Style)owner.FindResource("CoffeeOverlayScrollViewerStyle"),
            Width = 160,
            Height = 80,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = overlayContent
        };
        var tableFrame = new RoundedClipBorder
        {
            Style = (Style)owner.FindResource("CoffeeTableFrameStyle"),
            Width = 160,
            Height = 36,
            Child = new Border { Background = System.Windows.Media.Brushes.White }
        };

        var table = new DataGrid
        {
            Width = 240,
            Height = 105,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            IsReadOnly = true,
            ItemsSource = new[] { "Coffee" }
        };
        var tableColumn = new DataGridTextColumn
        {
            Header = "Drink",
            Binding = new Binding(),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            MinWidth = 100
        };
        table.Columns.Add(tableColumn);
        ScrollViewer.SetVerticalScrollBarVisibility(table, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(table, ScrollBarVisibility.Auto);

        var content = new StackPanel { Margin = new Thickness(12) };
        foreach (var control in new FrameworkElement[] { text, compactText, password, date, combo, calendar, scroll, overlay, tableFrame, table })
        {
            control.Margin = new Thickness(0, 0, 0, 4);
            content.Children.Add(control);
        }

        var host = new Window
        {
            Owner = owner,
            Content = content,
            Width = 440,
            Height = 780,
            ShowActivated = false,
            ShowInTaskbar = false,
            Opacity = 0
        };

        try
        {
            host.Show();
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            host.UpdateLayout();

            // Native text and password hosts remain available, including editing and selection.
            Assert.IsType<ScrollViewer>(text.Template.FindName("PART_ContentHost", text));
            Assert.IsType<ScrollViewer>(password.Template.FindName("PART_ContentHost", password));
            var compactHost = Assert.IsType<ScrollViewer>(
                compactText.Template.FindName("PART_ContentHost", compactText));
            var compactPresenter = Assert.IsType<ScrollContentPresenter>(
                compactHost.Template.FindName("PART_ScrollContentPresenter", compactHost));
            Assert.Equal(new Thickness(0), compactHost.Margin);
            Assert.Equal(compactText.Padding, compactHost.Padding);
            Assert.InRange(compactPresenter.ActualHeight, 20.0, 23.0);
            var characterRect = compactText.GetRectFromCharacterIndex(0);
            Assert.False(characterRect.IsEmpty);
            Assert.True(characterRect.Height > 0);
            Assert.True(compactPresenter.ActualHeight >= characterRect.Height);
            Assert.Equal(new CornerRadius(8),
                Assert.IsType<Border>(text.Template.FindName("InputChrome", text)).CornerRadius);
            Assert.Equal(new CornerRadius(8),
                Assert.IsType<Border>(password.Template.FindName("InputChrome", password)).CornerRadius);
            text.Select(0, 3);
            Assert.Equal("Cof", text.SelectedText);
            Assert.Equal("test-only", password.Password);

            var source = new TextBox { Text = "Coffee" };
            var binding = text.SetBinding(TextBox.TextProperty, new Binding(nameof(TextBox.Text)) { Source = source });
            Validation.MarkInvalid(binding,
                new ValidationError(new ExceptionValidationRule(), binding, "Test validation", null));
            Assert.True(Validation.GetHasError(text));
            Assert.Same(text.FindResource("ErrorBrush"), text.BorderBrush);
            Validation.ClearInvalid(binding);
            Assert.False(Validation.GetHasError(text));

            // Keep the DatePicker's own text parsing and popup parts.
            var dateText = Assert.IsType<DatePickerTextBox>(date.Template.FindName("PART_TextBox", date));
            Assert.IsType<Button>(date.Template.FindName("PART_Button", date));
            var datePopup = Assert.IsType<Popup>(date.Template.FindName("PART_Popup", date));
            Assert.IsType<Calendar>(datePopup.Child);
            date.SelectedDate = new DateTime(2026, 1, 15);
            Assert.False(string.IsNullOrWhiteSpace(dateText.Text));
            Assert.Equal(new DateTime(2026, 1, 15), date.SelectedDate);

            // Populate both native calendar grids and navigate forward one month.
            var item = Assert.IsType<CalendarItem>(calendar.Template.FindName("PART_CalendarItem", calendar));
            var month = Assert.IsType<Grid>(item.Template.FindName("PART_MonthView", item));
            var year = Assert.IsType<Grid>(item.Template.FindName("PART_YearView", item));
            Assert.NotEmpty(month.Children.OfType<CalendarDayButton>());
            Assert.NotEmpty(year.Children.OfType<CalendarButton>());
            var next = Assert.IsType<Button>(item.Template.FindName("PART_NextButton", item));
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, calendar.DisplayDate.Month);
            calendar.DisplayMode = CalendarMode.Year;
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            host.UpdateLayout();
            Assert.Equal(Visibility.Visible, year.Visibility);
            calendar.DisplayMode = CalendarMode.Month;
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            host.UpdateLayout();
            Assert.Equal(Visibility.Visible, month.Visibility);

            // Editing a custom drink type remains supported; selecting an item updates text.
            var editable = Assert.IsType<TextBox>(combo.Template.FindName("PART_EditableTextBox", combo));
            Assert.IsType<Popup>(combo.Template.FindName("PART_Popup", combo));
            Assert.Equal(Visibility.Visible, editable.Visibility);
            editable.Text = "Custom coffee";
            Assert.Equal("Custom coffee", combo.Text);
            combo.SelectedIndex = 1;
            Assert.Equal("Tea", combo.Text);
            combo.IsEditable = false;
            host.UpdateLayout();
            Assert.Equal(Visibility.Collapsed,
                Assert.IsType<TextBox>(combo.Template.FindName("PART_EditableTextBox", combo)).Visibility);
            Assert.Equal("Tea", combo.SelectedItem);

            // Actual ScrollViewer bars use the shared Track template and scroll both axes.
            var vertical = Assert.IsType<ScrollBar>(scroll.Template.FindName("PART_VerticalScrollBar", scroll));
            var horizontal = Assert.IsType<ScrollBar>(scroll.Template.FindName("PART_HorizontalScrollBar", scroll));
            var verticalTrack = Assert.IsType<Track>(vertical.Template.FindName("PART_Track", vertical));
            var horizontalTrack = Assert.IsType<Track>(horizontal.Template.FindName("PART_Track", horizontal));
            Assert.NotNull(vertical.Template.FindName("ScrollChrome", vertical));
            Assert.NotNull(horizontal.Template.FindName("ScrollChrome", horizontal));
            Assert.True(verticalTrack.IsDirectionReversed);
            Assert.False(horizontalTrack.IsDirectionReversed);
            Assert.Same(ScrollBar.PageUpCommand, verticalTrack.DecreaseRepeatButton.Command);
            Assert.Same(ScrollBar.PageRightCommand, horizontalTrack.IncreaseRepeatButton.Command);
            scroll.ScrollToVerticalOffset(80);
            scroll.ScrollToHorizontalOffset(60);
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            host.UpdateLayout();
            Assert.True(scroll.VerticalOffset > 0);
            Assert.True(scroll.HorizontalOffset > 0);
            Assert.True(ScrollBarAutoHide.GetIsEnabled(vertical));
            Assert.True(ScrollBarAutoHide.GetIsEnabled(horizontal));

            var overlayBar = Assert.IsType<ScrollBar>(overlay.Template.FindName("PART_VerticalScrollBar", overlay));
            var presenter = Assert.IsType<ScrollContentPresenter>(
                overlay.Template.FindName("PART_ScrollContentPresenter", overlay));
            Assert.Equal(Visibility.Collapsed, overlayBar.Visibility);
            var widthWithoutBar = presenter.ActualWidth;
            Assert.InRange(widthWithoutBar, 159.0, 161.0);
            var heightWithoutBar = presenter.ActualHeight;
            var overlayHorizontal = Assert.IsType<ScrollBar>(overlay.Template.FindName("PART_HorizontalScrollBar", overlay));
            Assert.Equal(Visibility.Collapsed, overlayHorizontal.Visibility);

            overlayContent.Height = 250;
            overlayContent.Width = 400;
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            host.UpdateLayout();
            Assert.Equal(Visibility.Visible, overlayBar.Visibility);
            Assert.Equal(Visibility.Visible, overlayHorizontal.Visibility);
            Assert.InRange(Math.Abs(presenter.ActualWidth - widthWithoutBar), 0.0, 0.5);
            Assert.InRange(Math.Abs(presenter.ActualHeight - heightWithoutBar), 0.0, 0.5);
            Assert.True(ScrollBarAutoHide.GetIsEnabled(overlayBar));
            overlay.ScrollToVerticalOffset(70);
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            host.UpdateLayout();
            Assert.True(overlay.VerticalOffset > 0);

            // DataGrid has its own native ScrollViewer layout: the columns and rows
            // must keep exactly the same available size as each scrollbar appears.
            var tableScroll = Assert.IsType<ScrollViewer>(FindVisualChild<ScrollViewer>(table));
            var tablePresenter = Assert.IsType<ScrollContentPresenter>(
                tableScroll.Template.FindName("PART_ScrollContentPresenter", tableScroll));
            var tableBar = Assert.IsType<ScrollBar>(
                tableScroll.Template.FindName("PART_VerticalScrollBar", tableScroll));
            var tableHorizontal = Assert.IsType<ScrollBar>(
                tableScroll.Template.FindName("PART_HorizontalScrollBar", tableScroll));
            Assert.Equal(Visibility.Collapsed, tableBar.Visibility);
            Assert.Equal(Visibility.Collapsed, tableHorizontal.Visibility);
            var tableWidth = tablePresenter.ActualWidth;
            var tableHeight = tablePresenter.ActualHeight;
            table.ItemsSource = Enumerable.Range(1, 25).Select(n => $"Coffee {n}").ToArray();
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            host.UpdateLayout();
            Assert.Equal(Visibility.Visible, tableBar.Visibility);
            Assert.InRange(tableBar.ActualWidth, 9.0, 11.0);
            Assert.InRange(Math.Abs(tablePresenter.ActualWidth - tableWidth), 0.0, 0.5);

            tableColumn.Width = new DataGridLength(400);
            host.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            host.UpdateLayout();
            Assert.Equal(Visibility.Visible, tableHorizontal.Visibility);
            Assert.InRange(tableHorizontal.ActualHeight, 9.0, 11.0);
            Assert.InRange(Math.Abs(tablePresenter.ActualHeight - tableHeight), 0.0, 0.5);

            var clip = Assert.IsType<System.Windows.Media.RectangleGeometry>(tableFrame.Clip);
            Assert.Equal(9.0, clip.RadiusX);
            Assert.Equal(9.0, clip.RadiusY);
            Assert.Equal(tableFrame.ActualWidth, clip.Rect.Width);
            Assert.Equal(new Thickness(0), tableFrame.Padding);
            var childClip = Assert.IsType<System.Windows.Media.RectangleGeometry>(tableFrame.Child.Clip);
            Assert.Equal(8.5, childClip.RadiusX);
            Assert.Equal(8.5, childClip.RadiusY);
            Assert.Equal(tableFrame.Child.RenderSize.Width, childClip.Rect.Width);
            tableFrame.Width = 200;
            host.UpdateLayout();
            Assert.Equal(200.0, Assert.IsType<System.Windows.Media.RectangleGeometry>(tableFrame.Clip).Rect.Width);
            var resizedChildClip = Assert.IsType<System.Windows.Media.RectangleGeometry>(tableFrame.Child.Clip);
            Assert.Equal(tableFrame.Child.RenderSize.Width, resizedChildClip.Rect.Width);
            Assert.InRange(resizedChildClip.Rect.Width, 197.0, 199.0);
        }
        finally
        {
            host.Close();
        }
    }

    private static void VerifyPosBonusPanel(Window owner)
    {
        // The real CartPanel and its native controls share this STA's production theme.
        var context = CreateContext(UserRole.Manager);
        var vm = context.CashierViewModel;
        var cart = new CartPanel { DataContext = vm };
        var host = new Window
        {
            Owner = owner, ShowInTaskbar = false, ShowActivated = false,
            Opacity = 0, Width = 350, Height = 620, Content = cart
        };
        try
        {
            host.Show();
            host.UpdateLayout();
            void RefreshView()
            {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                host.UpdateLayout();
            }

            var check = Assert.IsType<CheckBox>(cart.FindName("UseBonusesCheckBox"));
            var input = Assert.IsType<TextBox>(cart.FindName("BonusInput"));
            var max = Assert.IsType<Button>(cart.FindName("MaxBonusButton"));
            var available = Assert.IsType<TextBlock>(cart.FindName("BonusAvailableText"));
            var range = Assert.IsType<TextBlock>(cart.FindName("BonusRangeText"));
            var checkout = Assert.IsType<Button>(cart.FindName("CheckoutButton"));
            RefreshView();
            Assert.Same(vm.RedeemMaxBonusesCommand, max.Command);
            Assert.False(max.IsEnabled);
            Assert.False(input.IsEnabled);

            var load = LoadDrinkAsync(context);
            Assert.True(load.IsCompletedSuccessfully);
            vm.AddToCartCommand.Execute(load.Result);
            var select = SelectCustomerAsync(context);
            Assert.True(select.IsCompletedSuccessfully);
            RefreshView();

            Assert.True(max.IsEnabled);
            Assert.True(check.IsEnabled);
            Assert.False(check.IsChecked);
            Assert.False(input.IsEnabled);
            Assert.Equal("Available: 300", available.Text);
            Assert.Equal(Visibility.Collapsed, range.Visibility);

            void ClickMax()
            {
                // Use the real Button AutomationPeer: it invokes Click and the bound command.
                var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(max);
                ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke();
                RefreshView();
            }

            ClickMax();
            Assert.True(check.IsChecked);
            Assert.True(input.IsEnabled);
            Assert.Equal(vm.MaxRedeemableBonuses, vm.PointsToRedeem);
            Assert.Equal(vm.PointsToRedeem.ToString(), input.Text);

            var binding = input.GetBindingExpression(TextBox.TextProperty)!;
            input.SetCurrentValue(TextBox.TextProperty, "25");
            binding.UpdateSource();
            RefreshView();
            Assert.Equal(25, vm.PointsToRedeem);

            ClickMax();
            Assert.Equal(vm.MaxRedeemableBonuses, vm.PointsToRedeem);

            // Max also recovers invalid editor input when the bound amount is already Max.
            input.SetCurrentValue(TextBox.TextProperty, "invalid");
            binding.UpdateSource();
            RefreshView();
            Assert.True(Validation.GetHasError(input));
            Assert.False(checkout.IsEnabled);
            Assert.True(max.IsEnabled);
            ClickMax();
            Assert.False(Validation.GetHasError(input));
            Assert.True(checkout.IsEnabled);
            Assert.Equal(vm.MaxRedeemableBonuses.ToString(), input.Text);

            vm.UseBonuses = false;
            RefreshView();
            Assert.False(check.IsChecked);
            Assert.False(input.IsEnabled);
            Assert.Equal("0", input.Text);
            Assert.True(max.IsEnabled);

            vm.ClearCustomerCommand.Execute(null);
            RefreshView();
            Assert.False(max.IsEnabled);
            Assert.Equal("Available: 0", available.Text);
            Assert.Equal(Visibility.Collapsed, range.Visibility);

            // A larger balance than the cart cost reveals only the distinct order limit.
            var selectLargeBalance = SelectCustomerAsync(context, bonusBalance: 1000);
            Assert.True(selectLargeBalance.IsCompletedSuccessfully);
            RefreshView();
            Assert.Equal("Available: 1000", available.Text);
            Assert.True(vm.HasLowerRedemptionLimit);
            Assert.Equal(Visibility.Visible, range.Visibility);
            Assert.Equal($"Limit: {vm.MaxRedeemableBonuses}", range.Text);

            vm.ClearCartCommand.Execute(null);
            RefreshView();
            Assert.Equal(Visibility.Collapsed, range.Visibility);

            var panel = new CustomerPanel { DataContext = vm };
            host.Content = panel;
            RefreshView();
            var posTier = Assert.IsType<ContentControl>(panel.FindName("PosTierBadge"));
            VerifyTierBadge(posTier, "Gold");
            var pattern = Assert.IsType<Grid>(panel.FindName("PosCardPattern"));
            var status = Assert.IsType<TextBlock>(panel.FindName("PosCardStatusText"));
            var brush = Assert.IsType<System.Windows.Media.DrawingBrush>(pattern.Background);
            Assert.Equal(System.Windows.Media.TileMode.Tile, brush.TileMode);
            Assert.Equal(-28.0, Assert.IsType<System.Windows.Media.RotateTransform>(brush.Transform).Angle);
            Assert.Equal(CoreResources.StatusActive, status.Text);
            Assert.Equal("1000", Assert.IsType<TextBlock>(panel.FindName("PosCardBalance")).Text);

            // Rejected cards remain visible, with a different personalized pattern.
            var rejected = new Customer(1, "Another customer", 42, isActive: true) { Id = 12 };
            var blocked = new LoyaltyCard(rejected.Id, false) { Id = 102 };
            context.CustomerService.Setup(service => service.GetCustomerByCardAsync(
                blocked.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult<Customer>.Success(rejected));
            context.CustomerService.Setup(service => service.GetCustomerCardsAsync(
                rejected.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult<IReadOnlyList<LoyaltyCard>>.Success(new[] { blocked }));
            vm.CardNumberQuery = "102";
            var lookup = vm.FindCustomerCommand.ExecuteAsync();
            Assert.True(lookup.IsCompletedSuccessfully);
            RefreshView();
            Assert.True(vm.HasRejectedCustomer);
            Assert.Equal(CoreResources.StatusBlocked, status.Text);
            Assert.Null(vm.SelectedCard);
            var other = Assert.IsType<System.Windows.Media.DrawingBrush>(pattern.Background);
            Assert.NotSame(brush, other);
            Assert.NotEqual(brush.Viewport.Width, other.Viewport.Width);

            vm.ClearCustomerCommand.Execute(null);
            RefreshView();
            Assert.Null(posTier.Content);
            Assert.False(posTier.IsVisible);
            Assert.Same(System.Windows.Media.Brushes.Transparent, pattern.Background);
        }
        finally
        {
            host.Close();
        }
    }

    private static void VerifyVisualPolish(Window owner)
    {
        var beans = Assert.IsType<System.Windows.Media.DrawingBrush>(owner.FindResource("CoffeeBeanBackgroundBrush"));
        var questions = Assert.IsType<System.Windows.Media.DrawingBrush>(owner.FindResource("CoffeeQuestionBackgroundBrush"));
        Assert.Equal(System.Windows.Media.TileMode.Tile, beans.TileMode);
        Assert.Equal(System.Windows.Media.TileMode.Tile, questions.TileMode);
        Assert.NotSame(beans, questions);

        // Both actual vector tiles contain two staggered motifs at half-tile offsets.
        foreach (var brush in new[] { beans, questions })
        {
            var tile = Assert.IsType<System.Windows.Media.DrawingGroup>(brush.Drawing);
            Assert.Equal(3, tile.Children.Count);
            var firstMotif = Assert.IsType<System.Windows.Media.DrawingGroup>(tile.Children[1]);
            var secondMotif = Assert.IsType<System.Windows.Media.DrawingGroup>(tile.Children[2]);
            var firstCenter = firstMotif.Transform.Transform(new Point(0, 0));
            var secondCenter = secondMotif.Transform.Transform(new Point(0, 0));
            Assert.Equal(brush.Viewport.Width / 2, secondCenter.X - firstCenter.X);
            Assert.Equal(brush.Viewport.Height / 2, secondCenter.Y - firstCenter.Y);
        }
        Assert.Same(beans, owner.Background);

        // These are native WPF controls using the actual implicit styles.
        var check = new CheckBox { Content = "Available for sale", IsThreeState = true };
        var first = new RadioButton { Content = "First", GroupName = "VisualPolishTest" };
        var second = new RadioButton { Content = "Second", GroupName = "VisualPolishTest" };
        var panel = new StackPanel();
        panel.Children.Add(check);
        panel.Children.Add(first);
        panel.Children.Add(second);
        var host = new Window
        {
            Owner = owner, ShowInTaskbar = false, ShowActivated = false,
            Opacity = 0, Width = 260, Height = 180, Content = panel
        };
        try
        {
            host.Show();
            host.UpdateLayout();
            check.ApplyTemplate();
            first.ApplyTemplate();
            second.ApplyTemplate();
            var indicator = Assert.IsType<Border>(check.Template.FindName("Indicator", check));
            Assert.Equal(4.0, indicator.CornerRadius.TopLeft);
            var mark = Assert.IsType<System.Windows.Shapes.Path>(check.Template.FindName("CheckGlyph", check));
            var mixed = Assert.IsType<Border>(check.Template.FindName("MixedGlyph", check));
            Assert.Equal(Visibility.Collapsed, mark.Visibility);
            check.IsChecked = true;
            Assert.Equal(Visibility.Visible, mark.Visibility);
            check.IsChecked = null;
            Assert.Equal(Visibility.Collapsed, mark.Visibility);
            Assert.Equal(Visibility.Visible, mixed.Visibility);
            check.IsChecked = false;
            Assert.Equal(Visibility.Collapsed, mixed.Visibility);
            check.IsEnabled = false;
            Assert.Equal(0.5, check.Opacity);
            first.IsChecked = true;
            var dot = Assert.IsType<System.Windows.Shapes.Ellipse>(first.Template.FindName("RadioDot", first));
            Assert.Equal(Visibility.Visible, dot.Visibility);
            second.IsChecked = true;
            Assert.False(first.IsChecked);
            Assert.True(second.IsChecked);
            Assert.Equal(Visibility.Collapsed, dot.Visibility);
        }
        finally
        {
            host.Close();
        }

        // Reuse the production login command and verify the actual view follows it.
        var loginVm = new LoginViewModel(new Mock<CoffeeLoyalty.Core.Interfaces.Services.IAuthService>().Object);
        var login = new LoginWindow(loginVm)
        {
            Owner = owner, ShowInTaskbar = false, ShowActivated = false, Opacity = 0
        };
        try
        {
            login.Show();
            loginVm.SelectedRole = UserRole.Manager;
            login.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            login.UpdateLayout();

            var masked = Assert.IsType<PasswordBox>(login.FindName("ManagerPasswordBox"));
            var revealed = Assert.IsType<TextBox>(login.FindName("VisiblePasswordBox"));
            var toggle = Assert.IsType<ToggleButton>(login.FindName("PasswordVisibilityToggle"));
            Assert.Same(beans, login.Background);
            Assert.Same(loginVm.TogglePasswordVisibilityCommand, toggle.Command);
            Assert.True(toggle.IsEnabled);
            Assert.True(toggle.IsTabStop);
            Assert.True(masked.Padding.Right >= toggle.Width + toggle.Margin.Right);
            Assert.Equal(masked.Padding, revealed.Padding);
            masked.Password = "test-only";
            Assert.Equal("test-only", loginVm.Password);
            Assert.Equal(Visibility.Visible, masked.Visibility);
            Assert.Equal(Visibility.Collapsed, revealed.Visibility);
            Assert.False(toggle.IsChecked);
            Assert.Equal("Show password", System.Windows.Automation.AutomationProperties.GetName(toggle));

            toggle.Command.Execute(toggle.CommandParameter);
            Assert.True(loginVm.IsPasswordVisible);
            Assert.True(toggle.IsChecked);
            Assert.Equal("Hide password", System.Windows.Automation.AutomationProperties.GetName(toggle));
            Assert.Equal(Visibility.Collapsed, masked.Visibility);
            Assert.Equal(Visibility.Visible, revealed.Visibility);
            Assert.Equal("test-only", revealed.Text);
            revealed.SetCurrentValue(TextBox.TextProperty, "changed");
            revealed.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            Assert.Equal("changed", loginVm.Password);

            toggle.Command.Execute(toggle.CommandParameter);
            Assert.False(toggle.IsChecked);
            Assert.Equal(Visibility.Visible, masked.Visibility);
            Assert.Equal(Visibility.Collapsed, revealed.Visibility);
            Assert.Equal("changed", masked.Password);
            loginVm.SelectedRole = UserRole.Cashier;
            Assert.False(toggle.IsEnabled);
            Assert.Equal(string.Empty, loginVm.Password);
            Assert.False(loginVm.IsPasswordVisible);
        }
        finally
        {
            login.Close();
        }
    }

    private static void VerifyWindowChromeAndMessageDialogs(Window owner)
    {
        // Check shared title bar controls on the real main window.
        Assert.Equal(WindowStyle.None, owner.WindowStyle);
        Assert.NotNull(System.Windows.Shell.WindowChrome.GetWindowChrome(owner));
        var close = Assert.IsType<Button>(owner.Template.FindName("CaptionCloseButton", owner));
        var minimize = Assert.IsType<Button>(owner.Template.FindName("CaptionMinimizeButton", owner));
        var maximize = Assert.IsType<Button>(owner.Template.FindName("CaptionMaximizeButton", owner));
        Assert.Same(WindowChromeCommands.Close, close.Command);
        Assert.Same(WindowChromeCommands.Minimize, minimize.Command);
        Assert.Same(WindowChromeCommands.ToggleMaximize, maximize.Command);
        Assert.Same(owner, close.CommandParameter);
        Assert.True(System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(close));
        Assert.Equal(Visibility.Visible, minimize.Visibility);
        Assert.Equal(Visibility.Visible, maximize.Visibility);
        Assert.Equal(owner.Title,
            Assert.IsType<TextBlock>(owner.Template.FindName("WindowCaptionText", owner)).Text);

        // Use the real modal loop, closing it from the dispatcher to avoid user interaction.
        // Any assertion failure closes the dialog before propagating back to the STA test.
        bool? RunModal(MessageDialogKind kind, Action<MessageDialogWindow> action)
        {
            var dialog = new MessageDialogWindow("Test message", "Test title", kind)
            {
                Owner = owner,
                Opacity = 0,
                ShowActivated = false
            };
            ExceptionDispatchInfo? failure = null;
            dialog.Loaded += (_, _) =>
            {
                dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    try
                    {
                        dialog.UpdateLayout();
                        Assert.Same(owner, dialog.Owner);
                        Assert.Equal(WindowStyle.None, dialog.WindowStyle);
                        Assert.Equal(ResizeMode.NoResize, dialog.ResizeMode);
                        Assert.Equal("Test message", Assert.IsType<TextBlock>(dialog.FindName("MessageText")).Text);
                        Assert.NotNull(Assert.IsType<System.Windows.Shapes.Path>(dialog.FindName("MessageIcon")).Data);
                        Assert.Equal(Visibility.Collapsed,
                            Assert.IsType<Button>(dialog.Template.FindName("CaptionMinimizeButton", dialog)).Visibility);
                        Assert.Equal(Visibility.Collapsed,
                            Assert.IsType<Button>(dialog.Template.FindName("CaptionMaximizeButton", dialog)).Visibility);
                        var yes = Assert.IsType<Button>(dialog.FindName("AcceptButton"));
                        var no = Assert.IsType<Button>(dialog.FindName("DeclineButton"));
                        var confirmation = kind == MessageDialogKind.Confirmation;
                        Assert.Same(dialog.FindResource(confirmation ? "CoffeeQuestionBackgroundBrush" : "CreamBrush"),
                            dialog.Background);
                        Assert.Equal(confirmation, no.IsDefault);
                        Assert.Equal(!confirmation, yes.IsDefault);
                        Assert.Equal(confirmation ? Visibility.Visible : Visibility.Collapsed, no.Visibility);
                        Assert.Equal(confirmation ? "Yes" : CoreResources.BtnOk, yes.Content);
                        action(dialog);
                        Assert.False(dialog.IsVisible, "The modal action must close the window.");
                    }
                    catch (Exception exception)
                    {
                        failure = ExceptionDispatchInfo.Capture(exception);
                        dialog.Close();
                    }
                }));
            };
            var result = DialogHelper.ShowModalDialog(dialog);
            failure?.Throw();
            return result;
        }

        static void Click(MessageDialogWindow dialog, string name) =>
            Assert.IsType<Button>(dialog.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.True(RunModal(MessageDialogKind.Confirmation, dialog => Click(dialog, "AcceptButton")));
        Assert.False(RunModal(MessageDialogKind.Confirmation, dialog => Click(dialog, "DeclineButton")));
        Assert.False(RunModal(MessageDialogKind.Confirmation, dialog =>
            WindowChromeCommands.Close.Execute(dialog)));
        Assert.False(RunModal(MessageDialogKind.Confirmation, dialog =>
        {
            var escape = new System.Windows.Input.KeyEventArgs(
                System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(dialog)!, 0,
                System.Windows.Input.Key.Escape)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent
            };
            dialog.RaiseEvent(escape);
        }));
        Assert.True(RunModal(MessageDialogKind.Information, dialog => Click(dialog, "AcceptButton")));
        Assert.True(RunModal(MessageDialogKind.Warning, dialog => Click(dialog, "AcceptButton")));
        Assert.True(RunModal(MessageDialogKind.Error, dialog => Click(dialog, "AcceptButton")));
    }

    private sealed class TemporaryTransferFiles : IDisposable
    {
        public string DirectoryPath { get; } = Directory.CreateTempSubdirectory("CoffeeLoyalty-Issue116-").FullName;
        public string ImportPath { get; }
        public string ExportPath { get; }

        public TemporaryTransferFiles()
        {
            ImportPath = Path.Combine(DirectoryPath, "import.json");
            ExportPath = Path.Combine(DirectoryPath, "export.json");
            File.WriteAllText(ImportPath, "{}");
        }

        public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
    }

    private static TestContext CreateContext(UserRole role)
    {
        // Use the real Core session.

        var session = new EmployeeSession();

        var employee = new Employee(
            "test_employee",
            role,
            role == UserRole.Manager ? "test_password_not_used" : null,
            true)
        {
            Id = 1
        };

        // Arrange an already authenticated employee.
        // Password verification is not part of these tests.

        session.SetCurrentEmployee(employee);

        // Replace external dependencies.

        var employeeRepository =
            new Mock<IEmployeeRepository>(MockBehavior.Strict);

        var logService =
            new Mock<ILogService>();

        var customerService =
            new Mock<ICustomerService>(MockBehavior.Strict);

        customerService.Setup(s => s.GetCategoryNamesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyDictionary<int, string>>.Success(
                new Dictionary<int, string> { [1] = "Gold" }));

        var customerDialogService =
            new Mock<ICustomerDialogService>(MockBehavior.Strict);

        // Use the real Core authentication service.

        var authService = new AuthService(
            employeeRepository.Object,
            logService.Object,
            session);

        // Use the real CustomersViewModel.

        var customersViewModel = new CustomersViewModel(
            customerService.Object,
            authService,
            customerDialogService.Object);

        var drinkService =
            new Mock<IDrinkService>(MockBehavior.Strict);

        var purchaseService =
            new Mock<IPurchaseService>(MockBehavior.Strict);

        var cashierViewModel = new CashierViewModel(
            customerService.Object,
            drinkService.Object,
            new BonusService(),
            authService,
            session,
            customerDialogService.Object,
            purchaseService.Object,
            _ => { },
            _ => { });

        var drinkDialogService =
            new Mock<IDrinkDialogService>(MockBehavior.Strict);

        // Default response for automatic manager catalog initialization.
        drinkService.Setup(service => service.GetAllDrinksAsync(
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Drink>>.Success(
                Array.Empty<Drink>()));

        var drinksViewModel = new DrinksViewModel(
            drinkService.Object,
            authService,
            drinkDialogService.Object);

        logService.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LogEntry>>.Success(Array.Empty<LogEntry>()));

        var logsViewModel = new LogsViewModel(logService.Object, authService);
        var transferService = new Mock<IDataTransferService>(MockBehavior.Strict);
        var importExportViewModel = new ImportExportViewModel(transferService.Object, authService);
        var settingsViewModel = new SettingsViewModel(authService);

        // Use the real MainViewModel.

        var mainViewModel = new MainViewModel(
            authService,
            customersViewModel,
            cashierViewModel,
            drinksViewModel,
            logsViewModel,
            importExportViewModel,
            settingsViewModel);

        return new TestContext(
            mainViewModel,
            customersViewModel,
            authService,
            session,
            logService,
            cashierViewModel,
            drinkService,
            purchaseService,
            customerService,
            drinksViewModel,
            logsViewModel,
            importExportViewModel,
            settingsViewModel,
            transferService,
            drinkDialogService,
            customerDialogService);
    }

    private static T? FindVisualChild<T>(DependencyObject root, Func<T, bool>? predicate = null)
    where T : DependencyObject
    {
        if (root is T match && (predicate is null || predicate(match)))
            return match;

        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            var result = FindVisualChild<T>(child, predicate);

            if (result is not null)
                return result;
        }

        return null;
    }

    private sealed record TestContext(
        MainViewModel ViewModel,
        CustomersViewModel CustomersViewModel,
        AuthService AuthService,
        EmployeeSession Session,
        Mock<ILogService> LogService,
        CashierViewModel CashierViewModel,
        Mock<IDrinkService> DrinkService,
        Mock<IPurchaseService> PurchaseService,
        Mock<ICustomerService> CustomerService,
        DrinksViewModel DrinksViewModel,
        LogsViewModel LogsViewModel,
        ImportExportViewModel ImportExportViewModel,
        SettingsViewModel SettingsViewModel,
        Mock<IDataTransferService> TransferService,
        Mock<IDrinkDialogService> DrinkDialogService,
        Mock<ICustomerDialogService> CustomerDialogService);
}