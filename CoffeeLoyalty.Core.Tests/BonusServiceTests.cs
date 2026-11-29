// Overview of what is checked in this file:
// 1. Calculates earned bonuses for amounts 10.00, 0, and -5.00; positive gives non-negative points, zero and negative give 0.
// 2. Checks bonus eligibility for null customer, inactive customer, inactive card, active customer + card, and active customer only; blocks first three, allows last two.
// 3. Checks redeeming 50, 0, and 10 bonuses for balance 20 on a 10.00 order; rejects spending over balance or zero, allows spending 10.
// 4. Calculates max redeemable bonuses for a 5.00 order with balance 100 and final total with and without discount; max is non-negative, discounted total is in 0..5.00, zero spent keeps 5.00.
// 5. Calculates updated balance as "current - spent + earned" for two cases; 40 - 15 + 10 = 35, and 10 - 50 + 0 clamps at 0.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.BonusServiceTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Unit tests for BonusService: bonus accrual, customer and card eligibility, redemption check,
// max redemption, final total, and balance updates.
public class BonusServiceTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;
    private readonly BonusService _service = new();

    // Calculates earned bonuses for amounts 10.00, 0, and -5.00.
    // For a positive amount the result is non-negative; for zero and negative amounts earned bonuses equal 0.
    [Fact]
    public void CalculateEarnedBonuses_ComputesPointsFromPayableAmount()
    {
        // Calculate earned bonuses for positive, zero, and negative totals.
        int earned = _service.CalculateEarnedBonuses(10.00m, null);
        int zeroEarned = _service.CalculateEarnedBonuses(0m, null);
        int negativeEarned = _service.CalculateEarnedBonuses(-5.00m, null);

        // Verify earned bonuses and zero results for non-positive totals.
        Assert.True(earned >= 0);
        Assert.Equal(0, zeroEarned);
        Assert.Equal(0, negativeEarned);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Bonus Accrual Check",
        [
            ("Order 10.00 EUR", earned.ToString(), "ACCRUED OK"),
            ("Order 0.00 EUR", zeroEarned.ToString(), "ZERO OK"),
            ("Order -5.00 EUR", negativeEarned.ToString(), "CLAMPED OK")
        ]));
    }

    // Checks bonus eligibility for a null customer, inactive customer, inactive card,
    // active customer and card, and active customer without a card.
    // Bonuses are denied in the first three cases and allowed in the last two.
    [Fact]
    public void CanUseBonuses_ValidatesCustomerAndCardState()
    {
        // Create active and inactive customers and loyalty cards.
        Customer activeCustomer = new(1, "Anna", 50, isActive: true) { Id = 1 };
        Customer inactiveCustomer = new(1, "Anna", 50, isActive: false) { Id = 2 };
        LoyaltyCard activeCard = new(1, true) { Id = 10 };
        LoyaltyCard inactiveCard = new(1, false) { Id = 11 };

        // Check eligibility for each customer and card combination.
        OperationResult nullCustomerRes = _service.CanUseBonuses(null, activeCard);
        OperationResult inactiveCustomerRes = _service.CanUseBonuses(inactiveCustomer, activeCard);
        OperationResult inactiveCardRes = _service.CanUseBonuses(activeCustomer, inactiveCard);
        OperationResult activeBothRes = _service.CanUseBonuses(activeCustomer, activeCard);
        OperationResult activeCustomerOnlyRes = _service.CanUseBonuses(activeCustomer, null);

        // Verify denied and allowed outcomes.
        Assert.False(nullCustomerRes.IsSuccess);
        Assert.False(inactiveCustomerRes.IsSuccess);
        Assert.False(inactiveCardRes.IsSuccess);
        Assert.True(activeBothRes.IsSuccess);
        Assert.True(activeCustomerOnlyRes.IsSuccess);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Bonus Eligibility Check",
        [
            ("Null customer", nullCustomerRes.ErrorCode ?? "rejected", "REJECTED OK"),
            ("Inactive customer", inactiveCustomerRes.ErrorCode ?? "rejected", "REJECTED OK"),
            ("Inactive card", inactiveCardRes.ErrorCode ?? "rejected", "REJECTED OK"),
            ("Active customer + card", activeBothRes.IsSuccess.ToString(), "ALLOWED OK"),
            ("Active customer only", activeCustomerOnlyRes.IsSuccess.ToString(), "ALLOWED OK")
        ]));
    }

    // Checks redeeming 50, 0, and 10 bonuses for a customer with balance 20 on a 10.00 order.
    // Spending more than balance and spending zero are rejected; spending 10 of 20 is allowed.
    [Fact]
    public void ValidateBonusRedemption_ChecksBalanceAndOrderTotal()
    {
        // Create customer with 20 points and an active card.
        Customer customer = new(1, "Mark", 20, isActive: true) { Id = 1 };
        LoyaltyCard card = new(1, true) { Id = 10 };

        // Validate over-balance spend, zero spend, and valid spend.
        OperationResult insufficient = _service.ValidateBonusRedemption(customer, card, 50, 10.00m);
        Assert.False(insufficient.IsSuccess);

        OperationResult nonPositiveSpend = _service.ValidateBonusRedemption(customer, card, 0, 10.00m);
        Assert.False(nonPositiveSpend.IsSuccess);

        OperationResult valid = _service.ValidateBonusRedemption(customer, card, 10, 10.00m);
        Assert.True(valid.IsSuccess);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Bonus Redemption Validation Check",
        [
            ("Spend 50 / 20 balance", insufficient.ErrorCode ?? "rejected", "REJECTED OK"),
            ("Spend 0 points", nonPositiveSpend.ErrorCode ?? "rejected", "REJECTED OK"),
            ("Spend 10 / 20 balance", valid.IsSuccess.ToString(), "VALID OK")
        ]));
    }

    // Calculates max redeemable bonuses for a 5.00 order with balance 100 and final total with and without redemption.
    // Max redeemable is non-negative; final total after max redemption is within 0..5.00;
    // without redemption final total equals the full 5.00 amount.
    [Fact]
    public void CalculateMaxRedeemableBonuses_And_CalculateFinalAmount_AreConsistent()
    {
        // Calculate max redeemable points and final totals on a 5.00 EUR order.
        int maxRedeemable = _service.CalculateMaxRedeemableBonuses(5.00m, 100);
        decimal finalAmount = _service.CalculateFinalAmount(5.00m, maxRedeemable);
        decimal noDiscountTotal = _service.CalculateFinalAmount(5.00m, 0);

        // Verify bounds and unchanged total when 0 points are spent.
        Assert.True(maxRedeemable >= 0);
        Assert.InRange(finalAmount, 0m, 5.00m);
        Assert.Equal(5.00m, noDiscountTotal);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Max Redeemable & Final Total Check",
        [
            ("Order subtotal", "5.00 EUR", "BASE OK"),
            ("Max redeemable (bal 100)", maxRedeemable.ToString(), "CAPPED OK"),
            ("Final after max redeem", $"{finalAmount:0.00} EUR", "IN RANGE OK"),
            ("Final with 0 spent", $"{noDiscountTotal:0.00} EUR", "UNCHANGED OK")
        ]));
    }

    // Calculates new balance using "current - spent + earned" for two sets of numbers.
    // 40 - 15 + 10 = 35; for 10 - 50 + 0 balance does not go negative and equals 0.
    [Fact]
    public void CalculateUpdatedBalance_AppliesSpentAndEarnedPointsWithoutGoingNegative()
    {
        // Calculate normal balance update and clamped over-spend update.
        int normalBalance = _service.CalculateUpdatedBalance(40, 15, 10);
        int clampedBalance = _service.CalculateUpdatedBalance(10, 50, 0);

        // Verify expected balance values and zero floor.
        Assert.Equal(35, normalBalance);
        Assert.Equal(0, clampedBalance);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Updated Bonus Balance Check",
        [
            ("40 - 15 + 10", normalBalance.ToString(), "MATCHED OK"),
            ("10 - 50 + 0 (clamp)", clampedBalance.ToString(), "CLAMPED AT 0 OK")
        ]));
    }
}