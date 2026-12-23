using System;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.ViewModels;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class DrinkDialogViewModelTests
{
    // ==========================================
    // INITIALIZATION
    // ==========================================

    [Fact]
    public void Constructor_NewDrink_InitializesEmptyForm()
    {
        var viewModel = new DrinkDialogViewModel();

        Assert.True(viewModel.IsNewDrink);
        Assert.False(viewModel.IsEditMode);

        Assert.Equal(0, viewModel.DrinkId);

        Assert.Equal(string.Empty, viewModel.DrinkName);
        Assert.Equal(string.Empty, viewModel.DrinkType);
        Assert.Equal(string.Empty, viewModel.PriceText);

        Assert.True(viewModel.IsActive);

        Assert.Null(viewModel.DrinkImageLink);
        Assert.False(viewModel.HasImage);

        Assert.Null(viewModel.ErrorMessage);
        Assert.False(viewModel.HasError);

        Assert.Null(viewModel.AcceptedDrink);

        Assert.Equal(
            CoreResources.TitleNewDrink,
            viewModel.Title);

        Assert.Equal(
            CoreResources.BtnSave,
            viewModel.SaveCaption);
    }

    [Fact]
    public void Constructor_EditDrink_CopiesExistingValues()
    {
        var drink = CreateExistingDrink();

        var viewModel = new DrinkDialogViewModel(drink);

        Assert.False(viewModel.IsNewDrink);
        Assert.True(viewModel.IsEditMode);

        Assert.Equal(drink.Id, viewModel.DrinkId);

        Assert.Equal(
            drink.DrinkName,
            viewModel.DrinkName);

        Assert.Equal(
            drink.DrinkType,
            viewModel.DrinkType);

        Assert.Equal("3.80", viewModel.PriceText);

        Assert.Equal(
            drink.IsActive,
            viewModel.IsActive);

        Assert.Equal(
            drink.DrinkImageLink,
            viewModel.DrinkImageLink);

        Assert.True(viewModel.HasImage);

        Assert.Null(viewModel.AcceptedDrink);

        Assert.Equal(
            CoreResources.TitleEditDrink,
            viewModel.Title);
    }

    [Fact]
    public void Constructor_InactiveDrink_PreservesInactiveStatus()
    {
        var drink = CreateExistingDrink(
            isActive: false);

        var viewModel = new DrinkDialogViewModel(drink);

        Assert.False(viewModel.IsActive);
    }

    [Fact]
    public void Constructor_DrinkWithoutImage_HasNoImage()
    {
        var drink = new Drink(
            drinkName: "Americano",
            drinkPrice: 3.00m,
            drinkType: "Kohv",
            drinkImageLink: null)
        {
            Id = 3
        };

        var viewModel = new DrinkDialogViewModel(drink);

        Assert.Null(viewModel.DrinkImageLink);
        Assert.False(viewModel.HasImage);
    }

    // ==========================================
    // DRINK TYPES
    // ==========================================

    [Fact]
    public void Constructor_AvailableTypes_RemovesBlankAndDuplicateValues()
    {
        string[] types =
        [
            "Kohv",
            "Tee",
            "kohv",
            "  Tee  ",
            "",
            "   "
        ];

        var viewModel = new DrinkDialogViewModel(
            availableDrinkTypes: types);

        Assert.Equal(
            new[] { "Kohv", "Tee" },
            viewModel.AvailableDrinkTypes);
    }

    [Fact]
    public void Constructor_EditDrink_IncludesOriginalDrinkType()
    {
        var drink = new Drink(
            drinkName: "Hot chocolate",
            drinkPrice: 4.00m,
            drinkType: "Muu")
        {
            Id = 8
        };

        var viewModel = new DrinkDialogViewModel(
            initialDrink: drink,
            availableDrinkTypes:
                new[] { "Kohv", "Tee" });

        Assert.Contains(
            "Muu",
            viewModel.AvailableDrinkTypes);

        Assert.Equal(
            "Muu",
            viewModel.DrinkType);

        Assert.Equal(
            3,
            viewModel.AvailableDrinkTypes.Count);
    }

    [Fact]
    public void Constructor_AvailableTypes_CreatesIndependentCollection()
    {
        string[] types = ["Kohv", "Tee"];

        var viewModel = new DrinkDialogViewModel(
            availableDrinkTypes: types);

        types[0] = "Changed";

        Assert.Contains(
            "Kohv",
            viewModel.AvailableDrinkTypes);

        Assert.DoesNotContain(
            "Changed",
            viewModel.AvailableDrinkTypes);
    }

    // ==========================================
    // DRINK NAME VALIDATION
    // ==========================================

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void TryAccept_EmptyDrinkName_ReturnsValidationError(
        string name)
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.DrinkName = name;

        bool result = viewModel.TryAccept();

        Assert.False(result);
        Assert.True(viewModel.HasError);

        Assert.Equal(
            CoreResources.DrinkServiceNameRequired,
            viewModel.ErrorMessage);

        Assert.Null(viewModel.AcceptedDrink);
    }

    // ==========================================
    // DRINK TYPE VALIDATION
    // ==========================================

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void TryAccept_EmptyDrinkType_ReturnsValidationError(
        string type)
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.DrinkType = type;

        bool result = viewModel.TryAccept();

        Assert.False(result);
        Assert.True(viewModel.HasError);

        Assert.Equal(
            CoreResources.DrinkServiceTypeRequired,
            viewModel.ErrorMessage);

        Assert.Null(viewModel.AcceptedDrink);
    }

    // ==========================================
    // INVALID PRICE INPUT
    // ==========================================

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("abc")]
    [InlineData("€3.80")]
    [InlineData("1.2.3")]
    [InlineData("1,2,3")]
    [InlineData("1,234.50")]
    [InlineData("1 000")]
    [InlineData("1000000000000000000000000000000")]
    public void TryAccept_InvalidPrice_ReturnsValidationError(
        string price)
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.PriceText = price;

        bool result = viewModel.TryAccept();

        Assert.False(result);
        Assert.True(viewModel.HasError);

        Assert.Equal(
            CoreResources.ValDrinkPriceInvalid,
            viewModel.ErrorMessage);

        Assert.Null(viewModel.AcceptedDrink);

        // Invalid text remains available for correction.

        Assert.Equal(price, viewModel.PriceText);
    }

    // ==========================================
    // NON-POSITIVE PRICE VALIDATION
    // ==========================================

    [Theory]
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("0,00")]
    [InlineData("-1")]
    [InlineData("-2.50")]
    [InlineData("-2,50")]
    public void TryAccept_NonPositivePrice_ReturnsValidationError(
        string price)
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.PriceText = price;

        bool result = viewModel.TryAccept();

        Assert.False(result);
        Assert.True(viewModel.HasError);

        Assert.Equal(
            CoreResources.DrinkServicePricePositive,
            viewModel.ErrorMessage);

        Assert.Null(viewModel.AcceptedDrink);
    }

    // ==========================================
    // VALID PRICE INPUT
    // ==========================================

    [Theory]
    [InlineData("3.80")]
    [InlineData("3,80")]
    [InlineData(" 3.80 ")]
    [InlineData(" 3,80 ")]
    [InlineData("3.800")]
    public void TryAccept_ValidDecimalPrice_AcceptsPrice(
        string price)
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.PriceText = price;

        bool result = viewModel.TryAccept();

        Assert.True(result);
        Assert.False(viewModel.HasError);

        var accepted = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.Equal(
            3.80m,
            accepted.DrinkPrice);
    }

    [Fact]
    public void TryAccept_WholeNumberPrice_AcceptsPrice()
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.PriceText = "4";

        Assert.True(viewModel.TryAccept());

        var accepted = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.Equal(
            4.00m,
            accepted.DrinkPrice);
    }

    // ==========================================
    // SUCCESSFUL DRINK CREATION
    // ==========================================

    [Fact]
    public void TryAccept_ValidNewDrink_ReturnsCompleteDrinkData()
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.DrinkName = "  Cappuccino  ";
        viewModel.DrinkType = "  Kohv  ";
        viewModel.PriceText = "3.80";
        viewModel.IsActive = true;

        viewModel.DrinkImageLink =
            "assets/images/drinks/cappuccino.png";

        bool result = viewModel.TryAccept();

        Assert.True(result);

        Assert.False(viewModel.HasError);
        Assert.Null(viewModel.ErrorMessage);

        var drink = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.Equal(0, drink.Id);
        Assert.Equal("Cappuccino", drink.DrinkName);
        Assert.Equal("Kohv", drink.DrinkType);
        Assert.Equal(3.80m, drink.DrinkPrice);
        Assert.True(drink.IsActive);

        Assert.Equal(
            "assets/images/drinks/cappuccino.png",
            drink.DrinkImageLink);
    }

    [Fact]
    public void TryAccept_NewInactiveDrink_PreservesInactiveStatus()
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.IsActive = false;

        Assert.True(viewModel.TryAccept());

        var drink = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.False(drink.IsActive);
    }

    [Fact]
    public void TryAccept_DrinkWithoutImage_AllowsNullImage()
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.DrinkImageLink = null;

        Assert.True(viewModel.TryAccept());

        var drink = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.Null(drink.DrinkImageLink);
    }

    // ==========================================
    // SUCCESSFUL DRINK EDITING
    // ==========================================

    [Fact]
    public void TryAccept_ExistingDrink_PreservesDrinkId()
    {
        var drink = CreateExistingDrink();

        var viewModel = new DrinkDialogViewModel(drink);

        viewModel.DrinkName = "Large Cappuccino";
        viewModel.PriceText = "4.50";

        Assert.True(viewModel.TryAccept());

        var accepted = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.Equal(
            drink.Id,
            accepted.Id);

        Assert.Equal(
            "Large Cappuccino",
            accepted.DrinkName);

        Assert.Equal(
            4.50m,
            accepted.DrinkPrice);
    }

    [Fact]
    public void TryAccept_ExistingDrink_ReturnsDetachedInstance()
    {
        var original = CreateExistingDrink();

        var viewModel = new DrinkDialogViewModel(original);

        viewModel.DrinkName = "Updated Cappuccino";
        viewModel.PriceText = "5.00";
        viewModel.DrinkType = "Special";
        viewModel.IsActive = false;
        viewModel.DrinkImageLink = null;

        Assert.True(viewModel.TryAccept());

        var accepted = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.NotSame(original, accepted);

        // Accepted instance contains edited values.

        Assert.Equal(
            "Updated Cappuccino",
            accepted.DrinkName);

        Assert.Equal(
            5.00m,
            accepted.DrinkPrice);

        Assert.Equal(
            "Special",
            accepted.DrinkType);

        Assert.False(accepted.IsActive);
        Assert.Null(accepted.DrinkImageLink);

        // Original instance remains unchanged.

        Assert.Equal(
            "Cappuccino",
            original.DrinkName);

        Assert.Equal(
            3.80m,
            original.DrinkPrice);

        Assert.Equal(
            "Kohv",
            original.DrinkType);

        Assert.True(original.IsActive);

        Assert.Equal(
            "assets/images/drinks/cappuccino.png",
            original.DrinkImageLink);
    }

    [Fact]
    public void TryAccept_ExistingDrinkWithoutValidId_ReturnsError()
    {
        var original = new Drink(
            drinkName: "Cappuccino",
            drinkPrice: 3.80m,
            drinkType: "Kohv");

        var viewModel = new DrinkDialogViewModel(original);

        bool result = viewModel.TryAccept();

        Assert.False(result);
        Assert.True(viewModel.HasError);

        Assert.Equal(
            CoreResources.DrinkServiceIdPositive,
            viewModel.ErrorMessage);

        Assert.Null(viewModel.AcceptedDrink);
    }

    // ==========================================
    // CANCELLED EDITING
    // ==========================================

    [Fact]
    public void EditingWithoutAcceptance_DoesNotModifyOriginalDrink()
    {
        var original = CreateExistingDrink();

        var viewModel = new DrinkDialogViewModel(original);

        viewModel.DrinkName = "Changed";
        viewModel.DrinkType = "Changed type";
        viewModel.PriceText = "99.99";
        viewModel.IsActive = false;

        viewModel.DrinkImageLink =
            "assets/images/drinks/different.png";

        // Simulate cancellation by abandoning
        // the draft without calling TryAccept().

        Assert.Null(viewModel.AcceptedDrink);

        Assert.Equal(
            "Cappuccino",
            original.DrinkName);

        Assert.Equal(
            "Kohv",
            original.DrinkType);

        Assert.Equal(
            3.80m,
            original.DrinkPrice);

        Assert.True(original.IsActive);

        Assert.Equal(
            "assets/images/drinks/cappuccino.png",
            original.DrinkImageLink);
    }

    // ==========================================
    // IMAGE MANAGEMENT
    // ==========================================

    [Fact]
    public void DrinkImageLink_ValidReference_UpdatesImageState()
    {
        var viewModel = new DrinkDialogViewModel();

        viewModel.DrinkImageLink =
            "assets/images/drinks/latte.png";

        Assert.True(viewModel.HasImage);

        Assert.Equal(
            "assets/images/drinks/latte.png",
            viewModel.DrinkImageLink);
    }

    [Fact]
    public void DrinkImageLink_TrimsWhitespace()
    {
        var viewModel = new DrinkDialogViewModel();

        viewModel.DrinkImageLink =
            "  assets/images/drinks/tea.png  ";

        Assert.Equal(
            "assets/images/drinks/tea.png",
            viewModel.DrinkImageLink);

        Assert.True(viewModel.HasImage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void DrinkImageLink_EmptyReference_NormalizesToNull(
        string? imageLink)
    {
        var viewModel = new DrinkDialogViewModel();

        viewModel.DrinkImageLink = imageLink;

        Assert.Null(viewModel.DrinkImageLink);
        Assert.False(viewModel.HasImage);
    }

    [Fact]
    public void RemoveImage_ClearsDraftImageOnly()
    {
        var original = CreateExistingDrink();

        var viewModel = new DrinkDialogViewModel(original);

        Assert.True(viewModel.HasImage);

        viewModel.RemoveImage();

        Assert.False(viewModel.HasImage);
        Assert.Null(viewModel.DrinkImageLink);

        Assert.Equal(
            "assets/images/drinks/cappuccino.png",
            original.DrinkImageLink);
    }

    [Fact]
    public void RemoveImage_ThenAccept_ReturnsDrinkWithoutImage()
    {
        var original = CreateExistingDrink();

        var viewModel = new DrinkDialogViewModel(original);

        viewModel.RemoveImage();

        Assert.True(viewModel.TryAccept());

        var accepted = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.Null(accepted.DrinkImageLink);

        Assert.NotNull(original.DrinkImageLink);
    }

    // ==========================================
    // VALIDATION FEEDBACK LIFECYCLE
    // ==========================================

    [Fact]
    public void CorrectingInvalidInput_ClearsValidationFeedback()
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.PriceText = "invalid";

        Assert.False(viewModel.TryAccept());
        Assert.True(viewModel.HasError);

        viewModel.PriceText = "4.20";

        Assert.Null(viewModel.ErrorMessage);
        Assert.False(viewModel.HasError);

        Assert.True(viewModel.TryAccept());

        var accepted = Assert.IsType<Drink>(
            viewModel.AcceptedDrink);

        Assert.Equal(
            4.20m,
            accepted.DrinkPrice);
    }

    [Fact]
    public void EditingAfterAcceptance_ClearsAcceptedDrink()
    {
        var viewModel = CreateValidNewViewModel();

        Assert.True(viewModel.TryAccept());

        Assert.NotNull(viewModel.AcceptedDrink);

        viewModel.DrinkName = "New name";

        Assert.Null(viewModel.AcceptedDrink);
    }

    [Fact]
    public void FailedAcceptance_DoesNotReusePreviouslyAcceptedDrink()
    {
        var viewModel = CreateValidNewViewModel();

        Assert.True(viewModel.TryAccept());
        Assert.NotNull(viewModel.AcceptedDrink);

        viewModel.PriceText = "invalid";

        Assert.False(viewModel.TryAccept());

        Assert.Null(viewModel.AcceptedDrink);
        Assert.True(viewModel.HasError);
    }

    // ==========================================
    // PROPERTY CHANGE NOTIFICATIONS
    // ==========================================

    [Fact]
    public void ChangingDrinkImageLink_NotifiesImageState()
    {
        var viewModel = new DrinkDialogViewModel();

        var notifications =
            new System.Collections.Generic.List<string?>();

        viewModel.PropertyChanged += (_, args) =>
        {
            notifications.Add(args.PropertyName);
        };

        viewModel.DrinkImageLink =
            "assets/images/drinks/latte.png";

        Assert.Contains(
            nameof(DrinkDialogViewModel.DrinkImageLink),
            notifications);

        Assert.Contains(
            nameof(DrinkDialogViewModel.HasImage),
            notifications);
    }

    [Fact]
    public void ValidationFailure_NotifiesErrorState()
    {
        var viewModel = CreateValidNewViewModel();

        viewModel.PriceText = "invalid";

        var notifications =
            new System.Collections.Generic.List<string?>();

        viewModel.PropertyChanged += (_, args) =>
        {
            notifications.Add(args.PropertyName);
        };

        Assert.False(viewModel.TryAccept());

        Assert.Contains(
            nameof(DrinkDialogViewModel.ErrorMessage),
            notifications);

        Assert.Contains(
            nameof(DrinkDialogViewModel.HasError),
            notifications);
    }

    // ==========================================
    // TEST HELPERS
    // ==========================================

    private static Drink CreateExistingDrink(
        bool isActive = true)
    {
        return new Drink(
            drinkName: "Cappuccino",
            drinkPrice: 3.80m,
            drinkType: "Kohv",
            isActive: isActive,
            drinkImageLink:
                "assets/images/drinks/cappuccino.png")
        {
            Id = 1
        };
    }

    private static DrinkDialogViewModel CreateValidNewViewModel()
    {
        return new DrinkDialogViewModel(
            availableDrinkTypes:
                new[] { "Kohv", "Tee" })
        {
            DrinkName = "Cappuccino",
            DrinkType = "Kohv",
            PriceText = "3.80",
            IsActive = true
        };
    }
}