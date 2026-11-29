// Overview of what is checked in this file:
// 1. Creates a cart item "Latte x 3" and tries null drink and invalid quantities; checks subtotal = price * quantity (4.25 * 3 = 12.75), and null drink or quantity <= 0 throws exceptions.
// 2. Creates a purchase request without card (walk-in) and with card and bonuses, then passes invalid values; checks walk-in has CardId = null and 0 bonuses, card request keeps card and bonuses, and employeeId = 0, negative bonuses, cardId = 0, or null items throw exceptions.
// 3. Calls PurchaseResult.Success (with padded customer name) and PurchaseResult.Failure; checks success sets all receipt fields and trims name to "Anna", and failure sets IsSuccess = false, error message, and EMPTY_CART code.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CartAndCheckoutDtoTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Models;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Unit tests for cart and checkout DTOs and models: CartItem, PurchaseRequest, PurchaseResult.
public class CartAndCheckoutDtoTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // Creates a cart item "Latte x 3" and tries null drink and invalid quantities.
    // Subtotal equals price * quantity (4.25 * 3 = 12.75); null drink and quantity <= 0 are rejected with exceptions.
    [Fact]
    public void CartItem_CalculatesSubtotal_AndValidatesInputs()
    {
        // Create a drink and a cart item with 3 units.
        Drink latte = new("Latte", 4.25m, "Coffee", true, null) { Id = 1 };
        CartItem item = new(latte, 3);

        // Check subtotal, quantity, drink reference, and guard exceptions.
        Assert.Equal(12.75m, item.Subtotal);
        Assert.Equal(3, item.Quantity);
        Assert.Equal(latte, item.Drink);

        Assert.Throws<ArgumentNullException>(() => new CartItem(null!, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CartItem(latte, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CartItem(latte, -2));

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("CartItem Subtotal And Guards Check",
        [
            ("Subtotal (4.25 x 3)", $"{item.Subtotal:0.00}", "MATCHED OK"),
            ("Quantity", item.Quantity.ToString(), "MATCHED OK"),
            ("Drink name", item.Drink.DrinkName, "MATCHED OK"),
            ("Null drink guard", "ArgumentNullException", "THROWN OK"),
            ("Non-positive qty guards", "ArgumentOutOfRangeException", "THROWN OK")
        ]));
    }

    // Creates a purchase request without card (walk-in) and with card and bonuses, then passes invalid arguments.
    // Walk-in has CardId = null and 0 bonuses; card request keeps card and bonuses;
    // employeeId = 0, bonuses < 0, cardId = 0, and items = null throw exceptions.
    [Fact]
    public void PurchaseRequest_SupportsWalkInAndLoyaltyCard_AndValidatesFields()
    {
        // Create sample drink and cart items list.
        Drink espresso = new("Espresso", 2.50m, "Coffee", true, null) { Id = 2 };
        CartItem[] items = [new(espresso, 2)];

        // Create walk-in request and loyalty card request.
        PurchaseRequest walkIn = new(employeeId: 5, items: items);
        PurchaseRequest loyaltyOrder = new(employeeId: 5, items: items, bonusesToSpend: 15, cardId: 42);

        // Check walk-in defaults and loyalty request values.
        Assert.Equal(5, walkIn.EmployeeId);
        Assert.Null(walkIn.CardId);
        Assert.Equal(0, walkIn.BonusesToSpend);
        Assert.Single(walkIn.Items);

        Assert.Equal(42, loyaltyOrder.CardId);
        Assert.Equal(15, loyaltyOrder.BonusesToSpend);

        // Check invalid constructor arguments throw expected exceptions.
        Assert.Throws<ArgumentOutOfRangeException>(() => new PurchaseRequest(0, items));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PurchaseRequest(5, items, bonusesToSpend: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PurchaseRequest(5, items, cardId: 0));
        Assert.Throws<ArgumentNullException>(() => new PurchaseRequest(5, null!));

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("PurchaseRequest Walk-in, Card And Guards Check",
        [
            ("Walk-in card / bonuses", $"{walkIn.CardId?.ToString() ?? "null"} / {walkIn.BonusesToSpend}", "DEFAULT OK"),
            ("Loyalty card / bonuses", $"{loyaltyOrder.CardId} / {loyaltyOrder.BonusesToSpend}", "SET OK"),
            ("Invalid range guards", "ArgumentOutOfRangeException", "THROWN OK"),
            ("Null items guard", "ArgumentNullException", "THROWN OK")
        ]));
    }

    // Calls PurchaseResult.Success (with padded customer name) and PurchaseResult.Failure.
    // Success fills all receipt fields and trims customer name to "Anna";
    // failure has IsSuccess = false, keeps error message, and sets code EMPTY_CART.
    [Fact]
    public void PurchaseResult_SuccessAndFailure_PopulateExpectedProperties()
    {
        // Create sample drink and cart items list.
        Drink americano = new("Americano", 3.00m, "Coffee", true, null) { Id = 3 };
        CartItem[] items = [new(americano, 1)];

        // Build success result with spaces around customer name.
        PurchaseResult success = PurchaseResult.Success(
            purchaseId: 101,
            totalAmount: 3.00m,
            bonusesSpent: 5,
            bonusesEarned: 15,
            updatedBonusBalance: 40,
            items: items,
            customerName: "  Anna  ");

        // Check all success properties and trimmed customer name.
        Assert.True(success.IsSuccess);
        Assert.Equal(101, success.PurchaseId);
        Assert.Equal("Anna", success.CustomerName);
        Assert.Equal(3.00m, success.TotalAmount);
        Assert.Equal(5, success.BonusesSpent);
        Assert.Equal(15, success.BonusesEarned);
        Assert.Equal(40, success.UpdatedBonusBalance);
        Assert.Single(success.Items);

        // Build failure result and check error fields.
        PurchaseResult failure = PurchaseResult.Failure("Cart is empty.", "EMPTY_CART");
        Assert.False(failure.IsSuccess);
        Assert.Equal("Cart is empty.", failure.ErrorMessage);
        Assert.Equal("EMPTY_CART", failure.ErrorCode);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("PurchaseResult Success And Failure Check",
        [
            ("Success / Purchase ID", $"{success.IsSuccess} / {success.PurchaseId}", "POPULATED OK"),
            ("Customer name", $"'{success.CustomerName}'", "TRIMMED OK"),
            ("Spent / Earned / Bal", $"{success.BonusesSpent} / {success.BonusesEarned} / {success.UpdatedBonusBalance}", "MATCHED OK"),
            ("Failure / Code", $"{failure.IsSuccess} / {failure.ErrorCode}", "FAILED OK")
        ]));
    }
}