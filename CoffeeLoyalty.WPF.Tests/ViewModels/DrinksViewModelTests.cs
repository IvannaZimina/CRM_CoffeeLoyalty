using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;
using Moq;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class DrinksViewModelTests
{
    // ==========================================
    // CONSTRUCTOR VALIDATION
    // ==========================================

    [Fact]
    public void Constructor_NullDrinkService_ThrowsException()
    {
        var authService = new Mock<IAuthService>();
        var dialogService = new Mock<IDrinkDialogService>();

        Assert.Throws<ArgumentNullException>(() =>
            new DrinksViewModel(
                null!,
                authService.Object,
                dialogService.Object));
    }

    [Fact]
    public void Constructor_NullAuthService_ThrowsException()
    {
        var drinkService = new Mock<IDrinkService>();
        var dialogService = new Mock<IDrinkDialogService>();

        Assert.Throws<ArgumentNullException>(() =>
            new DrinksViewModel(
                drinkService.Object,
                null!,
                dialogService.Object));
    }

    [Fact]
    public void Constructor_NullDialogService_ThrowsException()
    {
        var drinkService = new Mock<IDrinkService>();
        var authService = new Mock<IAuthService>();

        Assert.Throws<ArgumentNullException>(() =>
            new DrinksViewModel(
                drinkService.Object,
                authService.Object,
                null!));
    }

    // ==========================================
    // INITIAL PRESENTATION STATE
    // ==========================================

    [Fact]
    public void Constructor_Manager_InitializesEmptyCatalog()
    {
        var context = new TestContext();

        var viewModel = context.ViewModel;

        Assert.True(viewModel.IsManager);
        Assert.True(viewModel.CanManageDrinks);

        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.IsCatalogLoaded);

        Assert.Empty(viewModel.Drinks);
        Assert.Null(viewModel.SelectedDrink);

        Assert.False(viewModel.HasSelectedDrink);

        Assert.Equal(0, viewModel.TotalDrinkCount);
        Assert.Equal(0, viewModel.VisibleDrinkCount);

        Assert.False(viewModel.HasDrinks);
        Assert.True(viewModel.IsEmpty);

        Assert.Null(viewModel.StatusMessage);
        Assert.Null(viewModel.ErrorMessage);

        Assert.False(viewModel.HasError);

        var filter = Assert.Single(
            viewModel.DrinkTypes);

        Assert.Null(filter.Value);

        Assert.Equal(
            CoreResources.LblAllDrinkTypes,
            filter.DisplayName);

        Assert.Equal(
            filter,
            viewModel.SelectedTypeFilter);
    }

    // ==========================================
    // ROLE RESTRICTIONS
    // ==========================================

    [Fact]
    public async Task Cashier_CannotManageDrinkCatalog()
    {
        var context = new TestContext(
            UserRole.Cashier);

        var viewModel = context.ViewModel;

        Assert.False(viewModel.IsManager);
        Assert.False(viewModel.CanManageDrinks);

        Assert.False(
            viewModel.LoadDrinksCommand.CanExecute(null));

        Assert.False(
            viewModel.SearchCommand.CanExecute(null));

        Assert.False(
            viewModel.AddDrinkCommand.CanExecute(null));

        Assert.False(
            viewModel.EditDrinkCommand.CanExecute(null));

        Assert.False(
            viewModel.ActivateDrinkCommand.CanExecute(null));

        Assert.False(
            viewModel.DeactivateDrinkCommand.CanExecute(null));

        // Direct command execution must also respect
        // the Manager authorization restriction.

        await viewModel.LoadAsync();

        await viewModel.AddDrinkCommand.ExecuteAsync();

        await viewModel.EditDrinkCommand.ExecuteAsync();

        await viewModel.ActivateDrinkCommand.ExecuteAsync();

        await viewModel.DeactivateDrinkCommand.ExecuteAsync();

        Assert.Empty(viewModel.Drinks);

        context.DrinkService.VerifyNoOtherCalls();
        context.DialogService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UnauthenticatedEmployee_CannotExecuteManagementCommands()
    {
        var context = new TestContext();

        context.EndSession();

        var viewModel = context.ViewModel;

        Assert.False(viewModel.IsManager);
        Assert.False(viewModel.CanManageDrinks);

        await viewModel.LoadAsync();

        await viewModel.AddDrinkCommand.ExecuteAsync();

        Assert.Empty(viewModel.Drinks);

        context.DrinkService.VerifyNoOtherCalls();
        context.DialogService.VerifyNoOtherCalls();
    }

    // ==========================================
    // CATALOG LOADING
    // ==========================================

    [Fact]
    public async Task LoadAsync_LoadsActiveAndInactiveDrinks()
    {
        var context = new TestContext();

        var active = CreateDrink(
            id: 1,
            name: "Cappuccino");

        var inactive = CreateDrink(
            id: 2,
            name: "Latte",
            isActive: false);

        await context.LoadCatalogAsync(
            active,
            inactive);

        var viewModel = context.ViewModel;

        Assert.Equal(2, viewModel.Drinks.Count);

        Assert.Contains(
            viewModel.Drinks,
            drink => drink.Id == 1 && drink.IsActive);

        Assert.Contains(
            viewModel.Drinks,
            drink => drink.Id == 2 && !drink.IsActive);

        Assert.Equal(2, viewModel.TotalDrinkCount);
        Assert.Equal(2, viewModel.VisibleDrinkCount);

        Assert.True(viewModel.IsCatalogLoaded);

        Assert.True(viewModel.HasDrinks);
        Assert.False(viewModel.IsEmpty);

        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.HasError);

        context.DrinkService.Verify(
            service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);

        context.DrinkService.Verify(
            service => service.GetAvailableDrinksAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task LoadAsync_EmptyCatalog_ExposesEmptyState()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync();

        Assert.True(context.ViewModel.IsCatalogLoaded);

        Assert.Empty(context.ViewModel.Drinks);

        Assert.True(context.ViewModel.IsEmpty);
        Assert.False(context.ViewModel.HasDrinks);

        Assert.Equal(
            CoreResources.MsgNoResults,
            context.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task LoadAsync_FailedResult_ExposesServiceError()
    {
        var context = new TestContext();

        context.DrinkService
            .Setup(service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<IReadOnlyList<Drink>>.Failure(
                    CoreResources.ErrorDatabaseConnection));

        await context.ViewModel.LoadAsync();

        Assert.False(
            context.ViewModel.IsCatalogLoaded);

        Assert.True(context.ViewModel.HasError);

        Assert.Equal(
            CoreResources.ErrorDatabaseConnection,
            context.ViewModel.ErrorMessage);

        Assert.False(context.ViewModel.IsBusy);
    }

    [Fact]
    public async Task LoadAsync_ServiceException_ExposesSafeErrorMessage()
    {
        var context = new TestContext();

        context.DrinkService
            .Setup(service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new InvalidOperationException(
                    "Internal database details"));

        await context.ViewModel.LoadAsync();

        Assert.True(context.ViewModel.HasError);

        Assert.Equal(
            CoreResources.ErrorDrinkOperationFailed,
            context.ViewModel.ErrorMessage);

        Assert.False(context.ViewModel.IsBusy);
    }

    [Fact]
    public async Task EnsureLoadedAsync_DoesNotLoadAlreadyLoadedCatalog()
    {
        var context = new TestContext();

        context.SetupCatalog(
            CreateDrink());

        await context.ViewModel.EnsureLoadedAsync();

        await context.ViewModel.EnsureLoadedAsync();

        await context.ViewModel.EnsureLoadedAsync();

        context.DrinkService.Verify(
            service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task LoadAsync_FailedRefresh_PreservesExistingCatalog()
    {
        var context = new TestContext();

        var drink = CreateDrink();

        await context.LoadCatalogAsync(drink);

        context.ViewModel.SelectedDrink = drink;

        context.DrinkService
            .Setup(service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<IReadOnlyList<Drink>>.Failure(
                    CoreResources.ErrorDatabaseConnection));

        await context.ViewModel.LoadAsync();

        Assert.Single(context.ViewModel.Drinks);

        Assert.Same(
            drink,
            context.ViewModel.SelectedDrink);

        Assert.True(context.ViewModel.IsCatalogLoaded);

        Assert.True(context.ViewModel.HasError);
    }

    // ==========================================
    // DRINK TYPES
    // ==========================================

    [Fact]
    public async Task LoadAsync_BuildsDistinctDrinkTypeFilters()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino", type: "Kohv"),
            CreateDrink(2, "Latte", type: "Kohv"),
            CreateDrink(3, "Tea", type: "Tee"));

        var filters = context.ViewModel.DrinkTypes;

        Assert.Equal(3, filters.Count);

        Assert.Null(filters[0].Value);

        Assert.Contains(
            filters,
            filter => filter.Value == "Kohv");

        Assert.Contains(
            filters,
            filter => filter.Value == "Tee");
    }

    // ==========================================
    // LOCAL SEARCH
    // ==========================================

    [Fact]
    public async Task SearchQuery_FiltersByDrinkNameImmediately()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino"),
            CreateDrink(2, "Latte"),
            CreateDrink(3, "Americano"));

        context.ViewModel.SearchQuery = "latte";

        var drink = Assert.Single(
            context.ViewModel.Drinks);

        Assert.Equal("Latte", drink.DrinkName);

        Assert.Equal(
            3,
            context.ViewModel.TotalDrinkCount);

        Assert.Equal(
            1,
            context.ViewModel.VisibleDrinkCount);

        // Searching is local and does not reload
        // the database catalog.

        context.DrinkService.Verify(
            service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task SearchQuery_IsCaseInsensitive()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino"),
            CreateDrink(2, "Latte"));

        context.ViewModel.SearchQuery = "  CAPPU  ";

        var drink = Assert.Single(
            context.ViewModel.Drinks);

        Assert.Equal(
            "Cappuccino",
            drink.DrinkName);
    }

    [Fact]
    public async Task SearchQuery_ClearingQuery_RestoresCatalog()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino"),
            CreateDrink(2, "Latte"));

        context.ViewModel.SearchQuery = "Latte";

        Assert.Single(
            context.ViewModel.Drinks);

        context.ViewModel.SearchQuery = string.Empty;

        Assert.Equal(
            2,
            context.ViewModel.Drinks.Count);
    }

    [Fact]
    public async Task SearchQuery_NoMatches_ExposesEmptyState()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink());

        context.ViewModel.SearchQuery =
            "Non-existent drink";

        Assert.Empty(
            context.ViewModel.Drinks);

        Assert.True(context.ViewModel.IsEmpty);

        Assert.Equal(
            CoreResources.MsgNoResults,
            context.ViewModel.StatusMessage);

        Assert.False(context.ViewModel.HasError);
    }

    [Fact]
    public async Task LiveSearch_PreservesSelectionWhenVisibleAndClearsHiddenSelection()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino"),
            CreateDrink(2, "Latte"));

        var selected = context.ViewModel.Drinks.Single(
            drink => drink.Id == 1);

        context.ViewModel.SelectedDrink = selected;
        context.ViewModel.SearchQuery = "cap";

        Assert.Same(selected, context.ViewModel.SelectedDrink);
        Assert.True(context.ViewModel.CanEditDrink);

        context.ViewModel.SearchQuery = "lat";

        Assert.Null(context.ViewModel.SelectedDrink);
        Assert.False(context.ViewModel.CanEditDrink);
        Assert.Equal("Latte", Assert.Single(context.ViewModel.Drinks).DrinkName);
    }

    [Fact]
    public async Task SearchCommand_RemainsAvailableAfterLiveFiltering()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino"),
            CreateDrink(2, "Latte"));

        context.ViewModel.SearchQuery = "lat";

        Assert.True(context.ViewModel.SearchCommand.CanExecute(null));
        context.ViewModel.SearchCommand.Execute(null);

        Assert.Equal("Latte", Assert.Single(context.ViewModel.Drinks).DrinkName);
        context.DrinkService.Verify(
            service => service.GetAllDrinksAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task SearchQuery_BeforeInitialLoad_IsAppliedWhenCatalogArrives()
    {
        var context = new TestContext();

        context.ViewModel.SearchQuery = "lat";

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino"),
            CreateDrink(2, "Latte"));

        Assert.Equal("Latte", Assert.Single(context.ViewModel.Drinks).DrinkName);
    }

    // ==========================================
    // TYPE FILTERING
    // ==========================================

    [Fact]
    public async Task SelectedTypeFilter_FiltersActiveAndInactiveDrinks()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino", type: "Kohv"),
            CreateDrink(
                2,
                "Latte",
                type: "Kohv",
                isActive: false),
            CreateDrink(3, "Tea", type: "Tee"));

        context.ViewModel.SelectedTypeFilter =
            context.ViewModel.DrinkTypes.Single(
                filter => filter.Value == "Kohv");

        Assert.Equal(
            2,
            context.ViewModel.Drinks.Count);

        Assert.All(
            context.ViewModel.Drinks,
            drink => Assert.Equal(
                "Kohv",
                drink.DrinkType));

        Assert.Contains(
            context.ViewModel.Drinks,
            drink => !drink.IsActive);
    }

    [Fact]
    public async Task SearchAndTypeFilter_CanBeCombined()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink(1, "Cappuccino", type: "Kohv"),
            CreateDrink(2, "Latte", type: "Kohv"),
            CreateDrink(3, "Black Tea", type: "Tee"),
            CreateDrink(4, "Green Tea", type: "Tee"));

        context.ViewModel.SelectedTypeFilter =
            context.ViewModel.DrinkTypes.Single(
                filter => filter.Value == "Tee");

        context.ViewModel.SearchQuery = "green";

        var drink = Assert.Single(
            context.ViewModel.Drinks);

        Assert.Equal(
            "Green Tea",
            drink.DrinkName);
    }

    // ==========================================
    // SELECTION AND COMMAND AVAILABILITY
    // ==========================================

    [Fact]
    public async Task SelectedDrink_UpdatesActionAvailability()
    {
        var context = new TestContext();

        var active = CreateDrink(
            id: 1,
            isActive: true);

        var inactive = CreateDrink(
            id: 2,
            name: "Latte",
            isActive: false);

        await context.LoadCatalogAsync(
            active,
            inactive);

        var viewModel = context.ViewModel;

        Assert.False(
            viewModel.EditDrinkCommand.CanExecute(null));

        Assert.False(
            viewModel.ActivateDrinkCommand.CanExecute(null));

        Assert.False(
            viewModel.DeactivateDrinkCommand.CanExecute(null));

        viewModel.SelectedDrink = active;

        Assert.True(viewModel.HasSelectedDrink);

        Assert.True(
            viewModel.EditDrinkCommand.CanExecute(null));

        Assert.False(
            viewModel.ActivateDrinkCommand.CanExecute(null));

        Assert.True(
            viewModel.DeactivateDrinkCommand.CanExecute(null));

        viewModel.SelectedDrink = inactive;

        Assert.True(
            viewModel.EditDrinkCommand.CanExecute(null));

        Assert.True(
            viewModel.ActivateDrinkCommand.CanExecute(null));

        Assert.False(
            viewModel.DeactivateDrinkCommand.CanExecute(null));

        viewModel.SelectedDrink = null;

        Assert.False(viewModel.HasSelectedDrink);

        Assert.False(
            viewModel.EditDrinkCommand.CanExecute(null));
    }

    [Fact]
    public async Task SelectedDrink_RejectsDrinkOutsideVisibleCatalog()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink());

        var externalDrink = CreateDrink(
            id: 99,
            name: "External drink");

        context.ViewModel.SelectedDrink =
            externalDrink;

        Assert.Null(
            context.ViewModel.SelectedDrink);
    }

    [Fact]
    public async Task LoadAsync_PreservesSelectionByDrinkId()
    {
        var context = new TestContext();

        var original = CreateDrink(
            id: 1,
            price: 3.80m);

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        var updated = CreateDrink(
            id: 1,
            price: 4.50m);

        context.SetupCatalog(updated);

        await context.ViewModel.LoadAsync();

        Assert.Same(
            updated,
            context.ViewModel.SelectedDrink);

        Assert.Equal(
            4.50m,
            context.ViewModel.SelectedDrink!.DrinkPrice);
    }

    // ==========================================
    // DRINK CREATION
    // ==========================================

    [Fact]
    public async Task AddDrinkCommand_Success_RefreshesCatalogAndRaisesEvent()
    {
        var context = new TestContext();

        var existing = CreateDrink();

        await context.LoadCatalogAsync(existing);

        var input = CreateDrink(
            id: 0,
            name: "Hot chocolate",
            price: 4.50m,
            type: "Muu");

        var created = CreateDrink(
            id: 2,
            name: "Hot chocolate",
            price: 4.50m,
            type: "Muu");

        context.DialogService
            .Setup(dialog => dialog.ShowEditor(
                null,
                It.IsAny<IReadOnlyList<string>>()))
            .Returns(input);

        context.DrinkService
            .Setup(service => service.AddDrinkAsync(
                input,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<Drink>.Success(created));

        context.SetupCatalog(
            existing,
            created);

        int eventCount = 0;

        context.ViewModel.CatalogChanged += (_, _) =>
            eventCount++;

        await context.ViewModel.AddDrinkCommand.ExecuteAsync();

        Assert.Equal(
            2,
            context.ViewModel.Drinks.Count);

        Assert.Equal(
            created.Id,
            context.ViewModel.SelectedDrink?.Id);

        Assert.Equal(
            CoreResources.MsgSavedSuccessfully,
            context.ViewModel.StatusMessage);

        Assert.False(context.ViewModel.HasError);

        Assert.Equal(1, eventCount);

        context.DrinkService.Verify(
            service => service.AddDrinkAsync(
                input,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AddDrinkCommand_Cancelled_DoesNotPersistOrRaiseEvent()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink());

        context.DialogService
            .Setup(dialog => dialog.ShowEditor(
                null,
                It.IsAny<IReadOnlyList<string>>()))
            .Returns((Drink?)null);

        int eventCount = 0;

        context.ViewModel.CatalogChanged += (_, _) =>
            eventCount++;

        await context.ViewModel.AddDrinkCommand.ExecuteAsync();

        context.DrinkService.Verify(
            service => service.AddDrinkAsync(
                It.IsAny<Drink>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        Assert.Single(context.ViewModel.Drinks);

        Assert.Equal(0, eventCount);
        Assert.False(context.ViewModel.HasError);

        Assert.False(context.ViewModel.IsBusy);
    }

    [Fact]
    public async Task AddDrinkCommand_Failure_PreservesExistingCatalog()
    {
        var context = new TestContext();

        await context.LoadCatalogAsync(
            CreateDrink());

        var input = CreateDrink(
            id: 0,
            name: "New drink");

        context.DialogService
            .Setup(dialog => dialog.ShowEditor(
                null,
                It.IsAny<IReadOnlyList<string>>()))
            .Returns(input);

        context.DrinkService
            .Setup(service => service.AddDrinkAsync(
                input,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<Drink>.Failure(
                    CoreResources.ErrorDatabaseConnection));

        int eventCount = 0;

        context.ViewModel.CatalogChanged += (_, _) =>
            eventCount++;

        await context.ViewModel.AddDrinkCommand.ExecuteAsync();

        Assert.Single(context.ViewModel.Drinks);

        Assert.True(context.ViewModel.HasError);

        Assert.Equal(
            CoreResources.ErrorDatabaseConnection,
            context.ViewModel.ErrorMessage);

        Assert.Equal(0, eventCount);
    }

    // ==========================================
    // DRINK EDITING
    // ==========================================

    [Fact]
    public async Task EditDrinkCommand_Success_UpdatesCatalog()
    {
        var context = new TestContext();

        var original = CreateDrink();

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        var updated = CreateDrink(
            id: original.Id,
            name: "Large Cappuccino",
            price: 4.50m);

        Drink? dialogInitialDrink = null;

        context.DialogService
            .Setup(dialog => dialog.ShowEditor(
                It.IsAny<Drink?>(),
                It.IsAny<IReadOnlyList<string>>()))
            .Callback<Drink?, IReadOnlyList<string>>(
                (drink, _) =>
                {
                    dialogInitialDrink = drink;
                })
            .Returns(updated);

        context.DrinkService
            .Setup(service => service.UpdateDrinkAsync(
                updated,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult.Success());

        context.SetupCatalog(updated);

        int eventCount = 0;

        context.ViewModel.CatalogChanged += (_, _) =>
            eventCount++;

        await context.ViewModel.EditDrinkCommand.ExecuteAsync();

        Assert.NotNull(dialogInitialDrink);

        Assert.NotSame(
            original,
            dialogInitialDrink);

        Assert.Equal(
            original.Id,
            dialogInitialDrink!.Id);

        Assert.Equal(
            3.80m,
            original.DrinkPrice);

        Assert.Equal(
            4.50m,
            context.ViewModel.SelectedDrink!.DrinkPrice);

        Assert.Equal(
            "Large Cappuccino",
            context.ViewModel.SelectedDrink.DrinkName);

        Assert.Equal(1, eventCount);

        context.DrinkService.Verify(
            service => service.UpdateDrinkAsync(
                updated,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task EditDrinkCommand_Cancelled_PreservesOriginalDrink()
    {
        var context = new TestContext();

        var original = CreateDrink();

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        context.DialogService
            .Setup(dialog => dialog.ShowEditor(
                It.IsAny<Drink?>(),
                It.IsAny<IReadOnlyList<string>>()))
            .Returns(
                (Drink? draft, IReadOnlyList<string> _) =>
                {
                    // Simulate editing a detached draft.

                    if (draft is not null)
                    {
                        draft.DrinkName = "Changed";
                        draft.DrinkPrice = 99.00m;
                    }

                    return null;
                });

        await context.ViewModel.EditDrinkCommand.ExecuteAsync();

        Assert.Equal(
            "Cappuccino",
            original.DrinkName);

        Assert.Equal(
            3.80m,
            original.DrinkPrice);

        Assert.Same(
            original,
            context.ViewModel.SelectedDrink);

        context.DrinkService.Verify(
            service => service.UpdateDrinkAsync(
                It.IsAny<Drink>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task EditDrinkCommand_ChangedDrinkId_RejectsUpdate()
    {
        var context = new TestContext();

        var original = CreateDrink(id: 1);

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        var invalidInput = CreateDrink(id: 99);

        context.DialogService
            .Setup(dialog => dialog.ShowEditor(
                It.IsAny<Drink?>(),
                It.IsAny<IReadOnlyList<string>>()))
            .Returns(invalidInput);

        await context.ViewModel.EditDrinkCommand.ExecuteAsync();

        Assert.True(context.ViewModel.HasError);

        Assert.Equal(
            CoreResources.DrinkServiceInvalidDrinkData,
            context.ViewModel.ErrorMessage);

        context.DrinkService.Verify(
            service => service.UpdateDrinkAsync(
                It.IsAny<Drink>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task EditDrinkCommand_Failure_PreservesOriginalValues()
    {
        var context = new TestContext();

        var original = CreateDrink();

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        var updated = CreateDrink(
            id: original.Id,
            price: 9.00m);

        context.DialogService
            .Setup(dialog => dialog.ShowEditor(
                It.IsAny<Drink?>(),
                It.IsAny<IReadOnlyList<string>>()))
            .Returns(updated);

        context.DrinkService
            .Setup(service => service.UpdateDrinkAsync(
                updated,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult.Failure(
                    CoreResources.ErrorDatabaseConnection));

        await context.ViewModel.EditDrinkCommand.ExecuteAsync();

        Assert.True(context.ViewModel.HasError);

        Assert.Same(
            original,
            context.ViewModel.SelectedDrink);

        Assert.Equal(
            3.80m,
            original.DrinkPrice);
    }

    // ==========================================
    // ACTIVATION AND DEACTIVATION
    // ==========================================

    [Fact]
    public async Task ActivateDrinkCommand_Confirmed_ActivatesDrink()
    {
        var context = new TestContext();

        var original = CreateDrink(
            isActive: false);

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        var updated = CreateDrink(
            isActive: true);

        context.DialogService
            .Setup(dialog => dialog.Confirm(
                CoreResources.DlgConfirmActivateDrink,
                CoreResources.TitleConfirmation))
            .Returns(true);

        context.DrinkService
            .Setup(service => service.SetActiveStatusAsync(
                original.Id,
                true,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult.Success());

        context.SetupCatalog(updated);

        int eventCount = 0;

        context.ViewModel.CatalogChanged += (_, _) =>
            eventCount++;

        await context.ViewModel.ActivateDrinkCommand.ExecuteAsync();

        Assert.True(
            context.ViewModel.SelectedDrink!.IsActive);

        Assert.False(original.IsActive);

        Assert.False(
            context.ViewModel.ActivateDrinkCommand.CanExecute(null));

        Assert.True(
            context.ViewModel.DeactivateDrinkCommand.CanExecute(null));

        Assert.Equal(1, eventCount);

        context.DrinkService.Verify(
            service => service.SetActiveStatusAsync(
                original.Id,
                true,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task DeactivateDrinkCommand_Confirmed_DeactivatesDrink()
    {
        var context = new TestContext();

        var original = CreateDrink(
            isActive: true);

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        var updated = CreateDrink(
            isActive: false);

        context.DialogService
            .Setup(dialog => dialog.Confirm(
                CoreResources.DlgConfirmDeactivate,
                CoreResources.TitleConfirmation))
            .Returns(true);

        context.DrinkService
            .Setup(service => service.SetActiveStatusAsync(
                original.Id,
                false,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult.Success());

        context.SetupCatalog(updated);

        await context.ViewModel.DeactivateDrinkCommand.ExecuteAsync();

        Assert.False(
            context.ViewModel.SelectedDrink!.IsActive);

        Assert.True(original.IsActive);

        // Deactivation does not delete the drink.

        Assert.Single(context.ViewModel.Drinks);

        Assert.True(
            context.ViewModel.ActivateDrinkCommand.CanExecute(null));

        Assert.False(
            context.ViewModel.DeactivateDrinkCommand.CanExecute(null));
    }

    [Fact]
    public async Task DeactivateDrinkCommand_ConfirmationRejected_DoesNotPersist()
    {
        var context = new TestContext();

        var original = CreateDrink();

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        context.DialogService
            .Setup(dialog => dialog.Confirm(
                CoreResources.DlgConfirmDeactivate,
                CoreResources.TitleConfirmation))
            .Returns(false);

        await context.ViewModel.DeactivateDrinkCommand.ExecuteAsync();

        Assert.True(original.IsActive);

        Assert.False(context.ViewModel.HasError);

        context.DrinkService.Verify(
            service => service.SetActiveStatusAsync(
                It.IsAny<int>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task DeactivateDrinkCommand_ServiceFailure_PreservesStatus()
    {
        var context = new TestContext();

        var original = CreateDrink();

        await context.LoadCatalogAsync(original);

        context.ViewModel.SelectedDrink = original;

        context.DialogService
            .Setup(dialog => dialog.Confirm(
                CoreResources.DlgConfirmDeactivate,
                CoreResources.TitleConfirmation))
            .Returns(true);

        context.DrinkService
            .Setup(service => service.SetActiveStatusAsync(
                original.Id,
                false,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult.Failure(
                    CoreResources.ErrorDatabaseConnection));

        await context.ViewModel.DeactivateDrinkCommand.ExecuteAsync();

        Assert.True(original.IsActive);

        Assert.True(
            context.ViewModel.SelectedDrink!.IsActive);

        Assert.True(context.ViewModel.HasError);
    }

    // ==========================================
    // COMMITTED WRITE AND FAILED REFRESH
    // ==========================================

    [Fact]
    public async Task AddDrinkCommand_SavedButRefreshFails_PreservesCommittedState()
    {
        var context = new TestContext();

        var existing = CreateDrink();

        await context.LoadCatalogAsync(existing);

        var input = CreateDrink(
            id: 0,
            name: "Mocha");

        var created = CreateDrink(
            id: 2,
            name: "Mocha");

        context.DialogService
            .Setup(dialog => dialog.ShowEditor(
                null,
                It.IsAny<IReadOnlyList<string>>()))
            .Returns(input);

        context.DrinkService
            .Setup(service => service.AddDrinkAsync(
                input,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<Drink>.Success(created));

        context.DrinkService
            .Setup(service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                OperationResult<IReadOnlyList<Drink>>.Failure(
                    CoreResources.ErrorDatabaseConnection));

        int eventCount = 0;

        context.ViewModel.CatalogChanged += (_, _) =>
            eventCount++;

        await context.ViewModel.AddDrinkCommand.ExecuteAsync();

        Assert.Equal(
            2,
            context.ViewModel.Drinks.Count);

        Assert.Contains(
            context.ViewModel.Drinks,
            drink => drink.Id == created.Id);

        Assert.Equal(
            CoreResources.MsgSavedSuccessfully,
            context.ViewModel.StatusMessage);

        Assert.Equal(
            CoreResources.ErrorDrinkCatalogRefreshFailed,
            context.ViewModel.ErrorMessage);

        Assert.True(context.ViewModel.HasError);

        Assert.Equal(1, eventCount);

        context.DrinkService.Verify(
            service => service.AddDrinkAsync(
                input,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // ==========================================
    // CONCURRENT OPERATION PREVENTION
    // ==========================================

    [Fact]
    public async Task LoadAsync_WhileBusy_PreventsConcurrentOperations()
    {
        var context = new TestContext();

        var completion =
            new TaskCompletionSource<
                OperationResult<IReadOnlyList<Drink>>>(
                    TaskCreationOptions.RunContinuationsAsynchronously);

        context.DrinkService
            .Setup(service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()))
            .Returns(completion.Task);

        Task firstLoad =
            context.ViewModel.LoadAsync();

        try
        {
            Assert.True(context.ViewModel.IsBusy);

            Assert.False(
                context.ViewModel.LoadDrinksCommand.CanExecute(null));

            Assert.False(
                context.ViewModel.AddDrinkCommand.CanExecute(null));

            Assert.False(
                context.ViewModel.EditDrinkCommand.CanExecute(null));

            Assert.False(
                context.ViewModel.ActivateDrinkCommand.CanExecute(null));

            Assert.False(
                context.ViewModel.DeactivateDrinkCommand.CanExecute(null));

            await context.ViewModel.LoadAsync();

            await context.ViewModel.AddDrinkCommand.ExecuteAsync();

            context.DrinkService.Verify(
                service => service.GetAllDrinksAsync(
                    It.IsAny<CancellationToken>()),
                Times.Once);

            context.DialogService.VerifyNoOtherCalls();
        }
        finally
        {
            completion.TrySetResult(
                OperationResult<IReadOnlyList<Drink>>.Success(
                    new[] { CreateDrink() }));

            await firstLoad;
        }

        Assert.False(context.ViewModel.IsBusy);

        Assert.True(
            context.ViewModel.LoadDrinksCommand.CanExecute(null));
    }

    // ==========================================
    // EMPLOYEE SESSION CLEANUP
    // ==========================================

    [Fact]
    public async Task RefreshPermissions_LoggedOut_ClearsCatalogAndSelection()
    {
        var context = new TestContext();

        var drink = CreateDrink();

        await context.LoadCatalogAsync(drink);

        context.ViewModel.SelectedDrink = drink;

        context.ViewModel.SearchQuery = "Coffee";

        context.EndSession();

        context.ViewModel.RefreshPermissions();

        Assert.False(context.ViewModel.IsManager);

        Assert.False(
            context.ViewModel.CanManageDrinks);

        Assert.Empty(context.ViewModel.Drinks);

        Assert.Null(context.ViewModel.SelectedDrink);

        Assert.Equal(
            string.Empty,
            context.ViewModel.SearchQuery);

        Assert.False(
            context.ViewModel.IsCatalogLoaded);

        Assert.Equal(
            0,
            context.ViewModel.TotalDrinkCount);

        Assert.Null(context.ViewModel.StatusMessage);
        Assert.Null(context.ViewModel.ErrorMessage);
    }

    [Fact]
    public async Task LoadAsync_SessionEndsDuringLoading_DiscardsResult()
    {
        var context = new TestContext();

        var completion =
            new TaskCompletionSource<
                OperationResult<IReadOnlyList<Drink>>>(
                    TaskCreationOptions.RunContinuationsAsynchronously);

        context.DrinkService
            .Setup(service => service.GetAllDrinksAsync(
                It.IsAny<CancellationToken>()))
            .Returns(completion.Task);

        Task loading =
            context.ViewModel.LoadAsync();

        context.EndSession();

        context.ViewModel.RefreshPermissions();

        completion.SetResult(
            OperationResult<IReadOnlyList<Drink>>.Success(
                new[] { CreateDrink() }));

        await loading;

        Assert.Empty(context.ViewModel.Drinks);

        Assert.Null(context.ViewModel.SelectedDrink);

        Assert.False(context.ViewModel.IsCatalogLoaded);

        Assert.False(context.ViewModel.IsBusy);

        Assert.False(context.ViewModel.CanManageDrinks);
    }

    // ==========================================
    // TEST DRINK FACTORY
    // ==========================================

    private static Drink CreateDrink(
        int id = 1,
        string name = "Cappuccino",
        decimal price = 3.80m,
        string type = "Kohv",
        bool isActive = true,
        string? imageLink =
            "assets/images/drinks/cappuccino.png")
    {
        return new Drink(
            drinkName: name,
            drinkPrice: price,
            drinkType: type,
            isActive: isActive,
            drinkImageLink: imageLink)
        {
            Id = id
        };
    }

    // ==========================================
    // TEST CONTEXT
    // ==========================================

    private sealed class TestContext
    {
        private Employee? _employee;

        public Mock<IDrinkService> DrinkService { get; }
            = new(MockBehavior.Strict);

        public Mock<IAuthService> AuthService { get; }
            = new(MockBehavior.Strict);

        public Mock<IDrinkDialogService> DialogService { get; }
            = new(MockBehavior.Strict);

        public DrinksViewModel ViewModel { get; }

        public TestContext(
            UserRole role = UserRole.Manager)
        {
            _employee = new Employee(
                "test_employee",
                role,
                role == UserRole.Manager
                    ? "test_password_not_used"
                    : null,
                true)
            {
                Id = 42
            };

            AuthService
                .SetupGet(service => service.IsAuthenticated)
                .Returns(() => _employee is not null);

            AuthService
                .SetupGet(service => service.CurrentEmployee)
                .Returns(() => _employee);

            AuthService
                .SetupGet(service => service.CurrentRole)
                .Returns(() =>
                    _employee is null
                        ? (UserRole?)null
                        : role);

            AuthService
                .Setup(service => service.HasPermission(
                    It.IsAny<UserRole>()))
                .Returns(
                    (UserRole requiredRole) =>
                        _employee is not null &&
                        (
                            role == UserRole.Manager ||
                            requiredRole == UserRole.Cashier
                        ));

            ViewModel = new DrinksViewModel(
                DrinkService.Object,
                AuthService.Object,
                DialogService.Object);
        }

        public void SetupCatalog(
            params Drink[] drinks)
        {
            DrinkService
                .Setup(service => service.GetAllDrinksAsync(
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(
                    OperationResult<IReadOnlyList<Drink>>
                        .Success(drinks));
        }

        public async Task LoadCatalogAsync(
            params Drink[] drinks)
        {
            SetupCatalog(drinks);

            await ViewModel.LoadAsync();
        }

        public void EndSession()
        {
            _employee = null;
        }
    }
}