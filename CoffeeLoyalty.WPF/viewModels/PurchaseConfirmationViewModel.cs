using System;
using System.Collections.Generic;
using System.Linq;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;

namespace CoffeeLoyalty.WPF.ViewModels;

// Displays a completed purchase without accessing
// persistence services or recalculating business values.

public sealed class PurchaseConfirmationViewModel : ViewModelBase
{
    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public PurchaseConfirmationViewModel(
        PurchaseResult purchaseResult)
    {
        ArgumentNullException.ThrowIfNull(purchaseResult);

        // Only successfully completed purchases
        // may be presented as confirmed.

        if (purchaseResult.IsFailure)
        {
            throw new ArgumentException(
                purchaseResult.ErrorMessage
                ?? CoreResources.StatusError,
                nameof(purchaseResult));
        }

        // A completed purchase must have a valid identifier.

        if (purchaseResult.PurchaseId <= 0)
        {
            throw new ArgumentException(
                CoreResources.StatusError,
                nameof(purchaseResult));
        }

        // A purchase confirmation must contain purchased items.

        if (purchaseResult.Items is null ||
            purchaseResult.Items.Count == 0)
        {
            throw new ArgumentException(
                CoreResources.PurchaseItemCollectionEmpty,
                nameof(purchaseResult));
        }

        if (purchaseResult.Items.Any(item =>
                item is null ||
                item.Drink is null ||
                item.Quantity <= 0))
        {
            throw new ArgumentException(
                CoreResources.StatusError,
                nameof(purchaseResult));
        }

        // Copy committed purchase information.

        PurchaseId = purchaseResult.PurchaseId;

        CustomerName =
            string.IsNullOrWhiteSpace(purchaseResult.CustomerName)
                ? null
                : purchaseResult.CustomerName.Trim();

        TotalAmount = purchaseResult.TotalAmount;

        BonusesSpent = purchaseResult.BonusesSpent;

        BonusesEarned = purchaseResult.BonusesEarned;

        UpdatedBonusBalance = purchaseResult.UpdatedBonusBalance;

        // Create a read-only presentation snapshot.
        // Changes to the original cart or drink objects
        // must not modify the displayed confirmation.

        Items = Array.AsReadOnly(
            purchaseResult.Items
                .Select(item =>
                    new PurchaseConfirmationItem(item))
                .ToArray());
    }

    // ==========================================
    // PURCHASE IDENTIFICATION
    // ==========================================

    public int PurchaseId { get; }

    // ==========================================
    // CUSTOMER INFORMATION
    // ==========================================

    public string? CustomerName { get; }

    public bool HasCustomer =>
        !string.IsNullOrWhiteSpace(CustomerName);

    public bool IsWalkInPurchase =>
        !HasCustomer;

    public bool ShowLoyaltySummary =>
        HasCustomer;

    // ==========================================
    // PURCHASED ITEMS
    // ==========================================

    public IReadOnlyList<PurchaseConfirmationItem> Items { get; }

    // ==========================================
    // FINAL PURCHASE TOTALS
    // ==========================================

    public decimal TotalAmount { get; }

    // ==========================================
    // LOYALTY INFORMATION
    // ==========================================

    public int BonusesSpent { get; }

    public int BonusesEarned { get; }

    public int UpdatedBonusBalance { get; }
}

// ==============================================
// READ-ONLY PURCHASE ITEM PRESENTATION MODEL
// ==============================================

// Stores the finalized information required
// for displaying a single purchase line.

public sealed class PurchaseConfirmationItem
{
    public PurchaseConfirmationItem(CartItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        DrinkName = item.Drink.DrinkName;

        DrinkImageLink = item.Drink.DrinkImageLink;

        Quantity = item.Quantity;

        // Use the subtotal calculated by the Core model.

        Subtotal = item.Subtotal;
    }

    public string DrinkName { get; }

    public string? DrinkImageLink { get; }

    public int Quantity { get; }

    public decimal Subtotal { get; }
}