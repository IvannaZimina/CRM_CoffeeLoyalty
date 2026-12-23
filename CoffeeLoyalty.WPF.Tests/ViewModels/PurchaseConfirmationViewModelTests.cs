using System;
using System.Collections.Generic;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.ViewModels;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class PurchaseConfirmationViewModelTests
{
    // ==========================================
    // CONSTRUCTOR VALIDATION
    // ==========================================

    [Fact]
    public void Constructor_RejectsNullPurchaseResult()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new PurchaseConfirmationViewModel(null!));

        Assert.Equal(
            "purchaseResult",
            exception.ParamName);
    }

    [Fact]
    public void Constructor_RejectsFailedPurchase()
    {
        var result = PurchaseResult.Failure(
            CoreResources.ErrorPurchaseProcessingFailed);

        var exception = Assert.Throws<ArgumentException>(() =>
            new PurchaseConfirmationViewModel(result));

        Assert.Equal(
            "purchaseResult",
            exception.ParamName);
    }

    [Fact]
    public void Constructor_RejectsEmptyPurchaseItems()
    {
        var result = PurchaseResult.Success(
            purchaseId: 1042,
            totalAmount: 0m,
            bonusesSpent: 0,
            bonusesEarned: 0,
            updatedBonusBalance: 0,
            items: Array.Empty<CartItem>());

        Assert.Throws<ArgumentException>(() =>
            new PurchaseConfirmationViewModel(result));
    }

    [Fact]
    public void Constructor_RejectsNullPurchaseItem()
    {
        var result = PurchaseResult.Success(
            purchaseId: 1042,
            totalAmount: 3.80m,
            bonusesSpent: 0,
            bonusesEarned: 0,
            updatedBonusBalance: 0,
            items: new CartItem[] { null! });

        Assert.Throws<ArgumentException>(() =>
            new PurchaseConfirmationViewModel(result));
    }

    // ==========================================
    // PURCHASE INFORMATION
    // ==========================================

    [Fact]
    public void Constructor_ExposesCommittedPurchaseId()
    {
        var result = CreateLoyaltyPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        Assert.Equal(1042, vm.PurchaseId);
    }

    [Fact]
    public void Constructor_ExposesPurchasedItems()
    {
        var result = CreateLoyaltyPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        Assert.Collection(
            vm.Items,

            item =>
            {
                Assert.Equal(
                    "Mocha",
                    item.DrinkName);

                Assert.Equal(
                    "assets/images/drinks/mocha.png",
                    item.DrinkImageLink);

                Assert.Equal(3, item.Quantity);

                Assert.Equal(13.50m, item.Subtotal);
            },

            item =>
            {
                Assert.Equal("Tea", item.DrinkName);
                Assert.Null(item.DrinkImageLink);
                Assert.Equal(1, item.Quantity);
                Assert.Equal(2.80m, item.Subtotal);
            });
    }

    [Fact]
    public void Constructor_UsesCommittedFinalAmount()
    {
        var result = CreateLoyaltyPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        // The confirmation must display the amount
        // returned by Core, without recalculating it.

        Assert.Equal(
            result.TotalAmount,
            vm.TotalAmount);

        Assert.Equal(
            16.20m,
            vm.TotalAmount);
    }

    // ==========================================
    // LOYALTY PURCHASE PRESENTATION
    // ==========================================

    [Fact]
    public void LoyaltyPurchase_DisplaysCustomerInformation()
    {
        var result = CreateLoyaltyPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        Assert.True(vm.HasCustomer);
        Assert.False(vm.IsWalkInPurchase);
        Assert.True(vm.ShowLoyaltySummary);

        Assert.Equal(
            "Mark Kask",
            vm.CustomerName);
    }

    [Fact]
    public void LoyaltyPurchase_DisplaysCommittedBonusInformation()
    {
        var result = CreateLoyaltyPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        Assert.Equal(10, vm.BonusesSpent);

        Assert.Equal(81, vm.BonusesEarned);

        Assert.Equal(111, vm.UpdatedBonusBalance);

        Assert.True(vm.ShowLoyaltySummary);
    }

    // ==========================================
    // WALK-IN PURCHASE PRESENTATION
    // ==========================================

    [Fact]
    public void WalkInPurchase_HidesLoyaltySummary()
    {
        var result = CreateWalkInPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        Assert.Null(vm.CustomerName);

        Assert.False(vm.HasCustomer);
        Assert.True(vm.IsWalkInPurchase);
        Assert.False(vm.ShowLoyaltySummary);

        Assert.Equal(0, vm.BonusesSpent);
        Assert.Equal(0, vm.BonusesEarned);
        Assert.Equal(0, vm.UpdatedBonusBalance);

        Assert.Equal(3.80m, vm.TotalAmount);

        Assert.Single(vm.Items);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void EmptyCustomerName_IsTreatedAsWalkInPurchase(
        string customerName)
    {
        var result = CreateWalkInPurchase();

        result.CustomerName = customerName;

        var vm = new PurchaseConfirmationViewModel(result);

        Assert.Null(vm.CustomerName);

        Assert.False(vm.HasCustomer);
        Assert.True(vm.IsWalkInPurchase);
        Assert.False(vm.ShowLoyaltySummary);
    }

    // ==========================================
    // RECEIPT SNAPSHOT AND READ-ONLY STATE
    // ==========================================

    [Fact]
    public void Confirmation_PreservesCommittedPurchaseValues()
    {
        var result = CreateLoyaltyPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        // Changing the original result must not modify
        // an already prepared purchase confirmation.

        result.PurchaseId = 9999;

        result.CustomerName = "Changed customer";

        result.TotalAmount = 999m;

        result.BonusesSpent = 0;

        result.BonusesEarned = 999;

        result.UpdatedBonusBalance = 9999;

        Assert.Equal(1042, vm.PurchaseId);

        Assert.Equal(
            "Mark Kask",
            vm.CustomerName);

        Assert.Equal(16.20m, vm.TotalAmount);

        Assert.Equal(10, vm.BonusesSpent);
        Assert.Equal(81, vm.BonusesEarned);
        Assert.Equal(111, vm.UpdatedBonusBalance);
    }

    [Fact]
    public void Confirmation_PreservesPurchasedItemSnapshot()
    {
        var result = CreateLoyaltyPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        var originalItem = result.Items[0];

        originalItem.Quantity = 10;

        originalItem.Drink.DrinkName =
            "Changed drink";

        originalItem.Drink.DrinkPrice = 99m;

        originalItem.Drink.DrinkImageLink =
            "changed.png";

        var receiptItem = vm.Items[0];

        Assert.Equal(
            "Mocha",
            receiptItem.DrinkName);

        Assert.Equal(
            "assets/images/drinks/mocha.png",
            receiptItem.DrinkImageLink);

        Assert.Equal(3, receiptItem.Quantity);

        Assert.Equal(13.50m, receiptItem.Subtotal);
    }

    [Fact]
    public void Confirmation_ItemCollectionIsReadOnly()
    {
        var result = CreateLoyaltyPurchase();

        var vm = new PurchaseConfirmationViewModel(result);

        var collection =
            Assert.IsAssignableFrom<
                IList<PurchaseConfirmationItem>>(vm.Items);

        Assert.True(collection.IsReadOnly);

        Assert.Throws<NotSupportedException>(() =>
            collection.Add(vm.Items[0]));

        Assert.Equal(2, vm.Items.Count);
    }

    // ==========================================
    // TEST DATA
    // ==========================================

    private static PurchaseResult CreateLoyaltyPurchase()
    {
        var mocha = new Drink(
            drinkName: "Mocha",
            drinkPrice: 4.50m,
            drinkType: "Coffee",
            isActive: true,
            drinkImageLink: "assets/images/drinks/mocha.png")
        {
            Id = 1
        };

        var tea = new Drink(
            drinkName: "Tea",
            drinkPrice: 2.80m,
            drinkType: "Tea")
        {
            Id = 2
        };

        var items = new[]
        {
            new CartItem(mocha, 3),
            new CartItem(tea, 1)
        };

        return PurchaseResult.Success(
            purchaseId: 1042,
            totalAmount: 16.20m,
            bonusesSpent: 10,
            bonusesEarned: 81,
            updatedBonusBalance: 111,
            items: items,
            customerName: "Mark Kask");
    }

    private static PurchaseResult CreateWalkInPurchase()
    {
        var coffee = new Drink(
            drinkName: "Cappuccino",
            drinkPrice: 3.80m,
            drinkType: "Coffee")
        {
            Id = 1
        };

        var items = new[]
        {
            new CartItem(coffee, 1)
        };

        return PurchaseResult.Success(
            purchaseId: 1043,
            totalAmount: 3.80m,
            bonusesSpent: 0,
            bonusesEarned: 0,
            updatedBonusBalance: 0,
            items: items);
    }
}