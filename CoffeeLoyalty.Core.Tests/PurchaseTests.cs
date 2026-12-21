using CoffeeLoyalty.Infrastructure.Data;
// Overview of what is checked in this file:
// 1. Purchase model validation and walk-in vs. card orders.
// 2. PurchaseRepository persistence, lookup, and NOT_FOUND handling.
// 3. Walk-in checkout receipt and line items.
// 4. Loyalty-card checkout bonuses, balance, and drink counters.
// 5. Full transaction rollback on line-item insert failure.
// 6. Denying unauthenticated checkout with UNAUTHENTICATED.
// 7. Preserving authoritative prices, bonus redemption, and detailed audit entries.
// 8. Rolling back receipt, existing and new counters if the final customer update fails.
// 9. Rolling back every write when cancelled before commit.
// 10. Keeping a committed checkout successful when audit logging fails.
// 11. Rejecting employee mismatch.
// 12. Rejecting checkout when the required EF Core factory is missing.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.PurchaseTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.Core.resources;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Unit and integration tests covering the Purchases section:
// 1) Purchase domain model validation and walk-in vs. card-linked initialization,
// 2) PurchaseRepository SQLite persistence and lookup queries,
// 3) PurchaseService end-to-end checkout, bonus updates, drink counters, and atomic rollback.
public class PurchaseTests
{
    private readonly ITestOutputHelper _output;

    public PurchaseTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // ==========================================
    // DOMAIN MODEL (Walk-in and card purchase invariants)
    // ==========================================

    // Tests Purchase domain model constructors and property guards for both walk-in and loyalty-card orders.
    [Fact]
    public void PurchaseModel_ValidatesFields_AndSupportsWalkInAndCard()
    {
        // Arrange: capture a reference timestamp for receipt creation.
        DateTime now = DateTime.UtcNow;

        // Act: construct a walk-in receipt where CardId is omitted (null).
        Purchase walkIn = new(
            employeeId: 2,
            totalAmount: 6.50m,
            bonusesSpent: 0,
            bonusesEarned: 0,
            cardId: null,
            timeStamp: now);

        // Assert: verify walk-in receipt stores null CardId and exact monetary/employee values.
        Assert.Null(walkIn.CardId);
        Assert.Equal(2, walkIn.EmployeeId);
        Assert.Equal(6.50m, walkIn.TotalAmount);

        // Act: construct a card-linked receipt with redeemed and earned loyalty points.
        Purchase withCard = new(
            employeeId: 2,
            totalAmount: 4.00m,
            bonusesSpent: 10,
            bonusesEarned: 20,
            cardId: 15,
            timeStamp: now);

        // Assert: verify loyalty card ID and bonus fields are preserved.
        Assert.Equal(15, withCard.CardId);
        Assert.Equal(10, withCard.BonusesSpent);
        Assert.Equal(20, withCard.BonusesEarned);

        // Assert: verify domain invariants reject non-positive IDs and negative amounts/bonuses.
        ArgumentOutOfRangeException badEmpEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(0, 5.00m, 0, 0));
        ArgumentOutOfRangeException negAmountEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(2, -1.00m, 0, 0));
        ArgumentOutOfRangeException negSpentEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(2, 5.00m, -5, 0));
        ArgumentOutOfRangeException negEarnedEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(2, 5.00m, 0, -5));
        ArgumentOutOfRangeException badCardEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(2, 5.00m, 0, 0, cardId: 0));
        int invalidCasesChecked = new object[] { badEmpEx, negAmountEx, negSpentEx, negEarnedEx, badCardEx }.Length;

        _output.WriteLine(TestReportTableBuilder.Build(
            "Purchase model invariants: walk-in keeps null CardId, card order stores bonuses, invalid inputs throw",
            [
                ("Walk-in purchase CardId", walkIn.CardId?.ToString() ?? "null", "null (no loyalty card)"),
                ("Walk-in EmployeeId & TotalAmount", $"{walkIn.EmployeeId} / {walkIn.TotalAmount:F2}", "2 / 6.50"),
                ("Card purchase CardId", withCard.CardId?.ToString() ?? "null", "15 (linked card)"),
                ("Card bonuses spent / earned", $"{withCard.BonusesSpent} / {withCard.BonusesEarned}", "10 / 20"),
                ("Invalid constructor cases rejected", $"{invalidCasesChecked} / 5", "All threw ArgumentOutOfRangeException")
            ]));
    }

    // ==========================================
    // REPOSITORY (Receipt header persistence and lookup)
    // ==========================================

    // Tests PurchaseRepository SQLite persistence, primary key assignment, ID lookup, and NOT_FOUND handling.
    [Fact]
    public async Task PurchaseRepository_PersistsAndQueriesHeaders()
    {
        // Arrange: create an isolated SQLite database with seeded employee, card, and customer rows.
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier);
        IPurchaseRepository repo = db.Purchases;

        Purchase purchase = new(
            employeeId: db.EmployeeId,
            totalAmount: 9.00m,
            bonusesSpent: 5,
            bonusesEarned: 45,
            cardId: db.CardId,
            timeStamp: DateTime.UtcNow);

        // Act: insert the purchase header into the PURCHASES table.
        OperationResult<Purchase> addResult = await repo.AddAsync(purchase);

        // Assert: verify insertion succeeded and SQLite generated a positive row ID.
        Assert.True(addResult.IsSuccess);
        Assert.True(addResult.Value!.Id > 0);

        int purchaseId = addResult.Value.Id;

        // Act: retrieve the newly saved purchase header by its generated primary key.
        OperationResult<Purchase> fetched = await repo.GetByIdAsync(purchaseId);

        // Assert: verify all persisted columns round-trip accurately from SQLite.
        Assert.True(fetched.IsSuccess);
        Assert.Equal(9.00m, fetched.Value!.TotalAmount);
        Assert.Equal(5, fetched.Value.BonusesSpent);
        Assert.Equal(45, fetched.Value.BonusesEarned);

        // Act & Assert: query a non-existent purchase ID and verify NOT_FOUND failure result.
        OperationResult<Purchase> missing = await repo.GetByIdAsync(99999);
        Assert.False(missing.IsSuccess);
        Assert.Equal("NOT_FOUND", missing.ErrorCode);

        _output.WriteLine(TestReportTableBuilder.Build(
            "PurchaseRepository persistence: header saved with generated ID, read back accurately, missing ID returns NOT_FOUND",
            [
                ("Whether AddAsync saved purchase header", addResult.IsSuccess.ToString(), $"True (ID = {purchaseId})"),
                ("Persisted TotalAmount / Bonuses", $"{fetched.Value.TotalAmount:F2} (-{fetched.Value.BonusesSpent}/+{fetched.Value.BonusesEarned})", "9.00 (-5/+45) saved"),
                ("Error code for non-existent ID 99999", missing.ErrorCode ?? "none", "NOT_FOUND")
            ]));
    }

    // ==========================================
    // CHECKOUT (Walk-in purchases and loyalty-card purchases)
    // ==========================================

    // Tests end-to-end walk-in checkout through PurchaseService without a loyalty card.
    [Fact]
    public async Task PurchaseService_WalkInCheckout_CreatesReceiptAndItems()
    {
        // Arrange: spin up test database with an active Cashier session and two Espresso items in the cart.
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier);

        PurchaseRequest request = new(
            employeeId: db.EmployeeId,
            items: [new CartItem(db.Espresso, 2)]);

        // Act: execute full checkout workflow.
        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        // Assert: verify receipt summary reflects 2 * 2.50 = 5.00 total and no loyalty bonus activity.
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.True(result.PurchaseId > 0);
        Assert.Equal(5.00m, result.TotalAmount);
        Assert.Equal(0, result.BonusesSpent);
        Assert.Equal(0, result.BonusesEarned);
        Assert.Null(result.CustomerName);
        await using var context = db.CreateContext();
        Purchase saved = await context.Purchases.SingleAsync();
        Assert.Null(saved.CardId);
        Assert.Empty(await context.UserDrinks.ToListAsync());
        Assert.Equal(db.InitialBonus, (await context.Customers.SingleAsync()).BonusBalance);

        // Assert: verify corresponding receipt line item was written to PURCHASE_ITEM.
        OperationResult<IReadOnlyList<PurchaseItem>> items =
            await db.PurchaseItems.GetByPurchaseIdAsync(result.PurchaseId);
        Assert.True(items.IsSuccess);
        PurchaseItem line = Assert.Single(items.Value!);
        Assert.Equal(db.Espresso.Id, line.DrinkId);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(2.50m, line.UnitPrice);

        _output.WriteLine(TestReportTableBuilder.Build(
            "Walk-in checkout: receipt (5.00) and PURCHASE_ITEM line created without customer or loyalty bonuses",
            [
                ("Whether walk-in checkout succeeded", result.IsSuccess.ToString(), $"True (Purchase #{result.PurchaseId})"),
                ("Total amount & bonuses (spent/earned)", $"{result.TotalAmount:F2} ({result.BonusesSpent}/{result.BonusesEarned})", "5.00 (0/0)"),
                ("CustomerName on walk-in receipt", result.CustomerName ?? "null", "null (walk-in order)"),
                ("PURCHASE_ITEM saved for Espresso", $"drinkId={line.DrinkId}, qty={line.Quantity}, price={line.UnitPrice:F2}", $"{items.Value!.Count} line item saved")
            ]));
    }

    // Tests end-to-end loyalty-card checkout: awards bonus points, updates customer balance, and increments USER_DRINK.
    [Fact]
    public async Task PurchaseService_CardCheckout_UpdatesBonusBalanceAndDrinkCounter()
    {
        // Arrange: prepare a cart with 2 Lattes (2 * 4.00 = 8.00) linked to the seeded customer's loyalty card.
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier);

        PurchaseRequest request = new(
            employeeId: db.EmployeeId,
            items: [new CartItem(db.Latte, 2)],
            bonusesToSpend: 0,
            cardId: db.CardId);

        // Act: process checkout with the active loyalty card.
        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        // Assert: verify receipt result includes customer display name, total amount, and earned bonuses.
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal("Test Customer", result.CustomerName);
        Assert.Equal(8.00m, result.TotalAmount);
        Assert.True(result.BonusesEarned > 0);
        Assert.Equal(db.InitialBonus + result.BonusesEarned, result.UpdatedBonusBalance);

        // Assert: verify the customer's persisted bonus balance in CUSTOMERS matches the receipt summary.
        Customer? customer = await db.Customers.GetByIdAsync(db.CustomerId);
        Assert.NotNull(customer);
        Assert.Equal(result.UpdatedBonusBalance, customer!.BonusBalance);

        // Assert: verify USER_DRINK counter recorded 2 units of Latte for this customer.
        OperationResult<IReadOnlyList<UserDrink>> counters =
            await db.UserDrinks.GetByCustomerIdAsync(db.CustomerId);
        Assert.True(counters.IsSuccess);
        UserDrink counter = Assert.Single(counters.Value!);
        Assert.Equal(db.Latte.Id, counter.DrinkId);
        Assert.Equal(2, counter.Quantity);

        _output.WriteLine(TestReportTableBuilder.Build(
            "Loyalty-card checkout: bonuses earned, customer balance updated in DB, and USER_DRINK counter incremented",
            [
                ("Customer & total amount on receipt", $"{result.CustomerName} — {result.TotalAmount:F2}", "Test Customer — 8.00"),
                ("Bonuses earned & new balance", $"+{result.BonusesEarned} -> {result.UpdatedBonusBalance}", $"From {db.InitialBonus} to {customer.BonusBalance} in DB"),
                ("USER_DRINK counter for Latte", $"drinkId={counter.DrinkId}, qty={counter.Quantity}", $"{counters.Value!.Count} counter updated to 2")
            ]));
    }

    // ==========================================
    // ROLLBACK (Failure during receipt item persistence)
    // ==========================================

    // Tests transaction atomicity: if saving line items fails mid-checkout, the purchase header and bonus balance roll back.
    [Fact]
    public async Task PurchaseService_WhenItemInsertFails_RollsBackEntireTransaction()
    {
        // Arrange: attach a SQLite trigger that aborts any INSERT into PURCHASE_ITEM.
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier);
        db.ExecuteSql("CREATE TRIGGER fail_item_insert BEFORE INSERT ON PURCHASE_ITEM BEGIN SELECT RAISE(ABORT, 'forced failure'); END;");

        PurchaseRequest request = new(
            employeeId: db.EmployeeId,
            items: [new CartItem(db.Espresso, 1)],
            cardId: db.CardId);

        // Act: attempt checkout while line-item insertion is rigged to fail.
        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        // Assert: verify checkout reports failure.
        Assert.False(result.IsSuccess);

        // Assert: verify the transaction rolled back and no orphaned header exists in PURCHASES.
        OperationResult<IReadOnlyList<Purchase>> purchases = await db.Purchases.GetAllAsync();
        Assert.True(purchases.IsSuccess);
        Assert.Empty(purchases.Value!);
        await using var context = db.CreateContext();
        Assert.Empty(await context.PurchaseItems.ToListAsync());
        Assert.Empty(await context.UserDrinks.ToListAsync());
        Assert.DoesNotContain(await db.Logs.GetAllAsync(), log => log.ActionType == "LogPurchase");

        // Assert: verify the customer's bonus balance remained unchanged at its initial value.
        Customer? customer = await db.Customers.GetByIdAsync(db.CustomerId);
        Assert.NotNull(customer);
        Assert.Equal(db.InitialBonus, customer!.BonusBalance);

        _output.WriteLine(TestReportTableBuilder.Build(
            "PURCHASE_ITEM insert failure: full transaction rolled back, zero purchases saved, bonus balance unchanged",
            [
                ("Whether checkout failed as expected", (!result.IsSuccess).ToString(), "True (checkout failed)"),
                ("Purchase headers left in PURCHASES", purchases.Value!.Count.ToString(), "0 (rolled back)"),
                ("Customer bonus balance (initial / after)", $"{db.InitialBonus} / {customer.BonusBalance}", (customer.BonusBalance == db.InitialBonus).ToString() + " (unchanged)")
            ]));
    }

    // ==========================================
    // AUTHORIZATION (Logged-out users)
    // ==========================================

    // Tests access control in PurchaseService when no employee session is signed in.
    [Fact]
    public async Task PurchaseService_Unauthenticated_DeniesCheckout()
    {
        // Arrange: create test environment with role = null (logged-out session).
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(null);

        PurchaseRequest request = new(
            employeeId: db.EmployeeId,
            items: [new CartItem(db.Espresso, 1)]);

        // Act: attempt to process a purchase without an active employee session.
        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        // Assert: verify checkout is rejected with UNAUTHENTICATED error code.
        Assert.False(result.IsSuccess);
        Assert.Equal("UNAUTHENTICATED", result.ErrorCode);
        await using var context = db.CreateContext();
        Assert.Empty(await context.Purchases.ToListAsync());

        _output.WriteLine(TestReportTableBuilder.Build(
            "Unauthenticated session attempting checkout: ProcessPurchaseAsync rejected with UNAUTHENTICATED",
            [
                ("Whether checkout was blocked", (!result.IsSuccess).ToString(), "True (logged out)"),
                ("Error code returned for missing session", result.ErrorCode ?? "none", "UNAUTHENTICATED")
            ]));
    }

    // ==========================================
    // BONUS REDEMPTION (Authoritative menu prices and receipt audit)
    // ==========================================

    // A cart with a stale price must use the saved menu price and the existing bonus formula.
    [Fact]
    public async Task PurchaseService_Redemption_UsesCurrentPriceAndPersistsAudit()
    {
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier);
        Drink staleLatte = new("Latte", 1.00m, "Coffee") { Id = db.Latte.Id };
        PurchaseRequest request = new(db.EmployeeId, [new CartItem(staleLatte, 2)],
            bonusesToSpend: 20, cardId: db.CardId);

        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        // Subtotal 8.00, discount 0.20, payable 7.80, earned 39, balance 30 - 20 + 39 = 49.
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(7.80m, result.TotalAmount);
        Assert.Equal(20, result.BonusesSpent);
        Assert.Equal(39, result.BonusesEarned);
        Assert.Equal(49, result.UpdatedBonusBalance);

        await using var context = db.CreateContext();
        Purchase header = await context.Purchases.SingleAsync();
        PurchaseItem item = await context.PurchaseItems.SingleAsync();
        UserDrink counter = await context.UserDrinks.SingleAsync();
        Customer customer = await context.Customers.SingleAsync();
        LogEntry log = Assert.Single(await db.Logs.GetAllAsync(), entry => entry.ActionType == "LogPurchase");

        Assert.Equal(result.PurchaseId, header.Id);
        Assert.Equal(db.CardId, header.CardId);
        Assert.Equal(db.EmployeeId, header.EmployeeId);
        Assert.Equal(7.80m, header.TotalAmount);
        Assert.Equal(20, header.BonusesSpent);
        Assert.Equal(39, header.BonusesEarned);
        Assert.Equal(header.Id, item.PurchaseId);
        Assert.Equal(db.Latte.Id, item.DrinkId);
        Assert.Equal(4.00m, item.UnitPrice);
        Assert.Equal(2, item.Quantity);
        Assert.Equal(db.CardId, counter.CardId);
        Assert.Equal(db.Latte.Id, counter.DrinkId);
        Assert.Equal(2, counter.Quantity);
        Assert.Equal(49, customer.BonusBalance);
        Assert.Equal(1, customer.CategoryId);
        Assert.Equal(header.Id, log.ObjectId);
        Assert.Equal(db.EmployeeId, log.EmployeeId);
        Assert.Equal("Purchase", log.ObjectType);
        Assert.Equal(string.Format(CoreResources.LogPurchaseCompletedDetails,
            header.Id, header.TotalAmount, header.BonusesSpent, header.BonusesEarned), log.Description);

        _output.WriteLine(TestReportTableBuilder.Build("Checkout Bonus Redemption And Audit Check",
        [
            ("Cart / saved unit price", $"{staleLatte.DrinkPrice:F2} / {item.UnitPrice:F2}", "DB PRICE OK"),
            ("Subtotal / payable", $"8.00 / {header.TotalAmount:F2}", "DISCOUNT OK"),
            ("Bonuses spent / earned", $"{header.BonusesSpent} / {header.BonusesEarned}", "20 / 39 OK"),
            ("Saved customer balance", customer.BonusBalance.ToString(), "49 OK"),
            ("Customer category", customer.CategoryId.ToString(), "PRESERVED OK"),
            ("Receipt and audit ID", $"{header.Id} / {log.ObjectId}", "MATCHED OK")
        ]));
    }

    // ==========================================
    // TRANSACTION CONSISTENCY (Late failures and cancellation)
    // ==========================================

    // Fails the last database write after the receipt and loyalty counters have been saved.
    [Fact]
    public async Task PurchaseService_WhenCustomerUpdateFails_RollsBackAllWrites()
    {
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier);
        await db.SeedCounterAsync(db.Espresso.Id, 3);

        // Force failure only when checkout attempts to update the customer's balance.
        db.ExecuteSql("CREATE TRIGGER fail_balance_update BEFORE UPDATE OF bonusBalance ON CUSTOMERS BEGIN SELECT RAISE(ABORT, 'forced failure'); END;");
        PurchaseRequest request = new(db.EmployeeId,
            [new CartItem(db.Espresso, 2), new CartItem(db.Latte, 1)],
            bonusesToSpend: 10, cardId: db.CardId);

        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal("PURCHASE_PROCESS_ERROR", result.ErrorCode);
        Assert.Equal(CoreResources.ErrorPurchaseProcessingFailed, result.ErrorMessage);

        // Open a new context after transaction disposal to verify committed database state.
        await using var context = db.CreateContext();
        Assert.Empty(await context.Purchases.ToListAsync());
        Assert.Empty(await context.PurchaseItems.ToListAsync());
        UserDrink counter = await context.UserDrinks.SingleAsync();
        Customer customer = await context.Customers.SingleAsync();
        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();

        Assert.Equal(db.Espresso.Id, counter.DrinkId);
        Assert.Equal(3, counter.Quantity);
        Assert.Equal(db.InitialBonus, customer.BonusBalance);
        Assert.DoesNotContain(logs, entry => entry.ActionType == "LogPurchase");
        Assert.Contains(logs, entry => entry.ActionType == "ErrorPurchaseFailed");

        _output.WriteLine(TestReportTableBuilder.Build("Checkout Late Failure Rollback Check",
        [
            ("Error code", result.ErrorCode!, "FAILED OK"),
            ("Receipt headers / items", "0 / 0", "ROLLED BACK OK"),
            ("Existing Espresso counter", counter.Quantity.ToString(), "3 PRESERVED OK"),
            ("New Latte counter", "0", "ROLLED BACK OK"),
            ("Customer bonus balance", customer.BonusBalance.ToString(), "30 PRESERVED OK"),
            ("Success audit events", "0", "NONE OK")
        ]));
    }

    // Cancels after the real customer repository saves the final balance inside the transaction.
    [Fact]
    public async Task PurchaseService_CancelledAfterBalanceUpdate_RollsBackAllWrites()
    {
        using CancellationTokenSource source = new();
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier, source);
        await db.SeedCounterAsync(db.Espresso.Id, 3);
        PurchaseRequest request = new(db.EmployeeId,
            [new CartItem(db.Espresso, 2), new CartItem(db.Latte, 1)],
            bonusesToSpend: 10, cardId: db.CardId);

        Exception? error = await Record.ExceptionAsync(
            () => db.Service.ProcessPurchaseAsync(request, source.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.True(source.IsCancellationRequested);

        await using var context = db.CreateContext();
        Assert.Empty(await context.Purchases.ToListAsync());
        Assert.Empty(await context.PurchaseItems.ToListAsync());
        UserDrink counter = await context.UserDrinks.SingleAsync();
        Customer customer = await context.Customers.SingleAsync();
        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();
        LogEntry cancellationLog = Assert.Single(logs,
            entry => entry.ActionType == "ErrorPurchaseFailed");

        Assert.Equal(db.Espresso.Id, counter.DrinkId);
        Assert.Equal(3, counter.Quantity);
        Assert.Equal(db.InitialBonus, customer.BonusBalance);
        Assert.Equal(CoreResources.LogPurchaseCancelled, cancellationLog.Description);
        Assert.DoesNotContain(logs, entry => entry.ActionType == "LogPurchase");

        _output.WriteLine(TestReportTableBuilder.Build("Checkout Cancellation Before Commit Check",
        [
            ("Exception", error!.GetType().Name, "PROPAGATED OK"),
            ("After balance update", source.IsCancellationRequested.ToString(), "CANCELLED OK"),
            ("Receipt headers / items", "0 / 0", "ROLLED BACK OK"),
            ("Existing Espresso counter", counter.Quantity.ToString(), "3 PRESERVED OK"),
            ("New Latte counter", "0", "ROLLED BACK OK"),
            ("Customer balance", customer.BonusBalance.ToString(), "30 PRESERVED OK"),
            ("Cancellation audit", cancellationLog.Description, "LOGGED OK")
        ]));
    }

    // ==========================================
    // AUDIT AND ACCESS (Committed purchase results and authorization safeguards)
    // ==========================================

    [Fact]
    public async Task PurchaseService_AuditFailure_DoesNotMisreportCommittedCheckout()
    {
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier);
        db.ExecuteSql("CREATE TRIGGER fail_purchase_audit BEFORE INSERT ON LOGS BEGIN SELECT RAISE(ABORT, 'forced failure'); END;");
        PurchaseRequest request = new(db.EmployeeId, [new CartItem(db.Espresso, 2)],
            cardId: db.CardId);

        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        await using var context = db.CreateContext();
        Purchase header = await context.Purchases.SingleAsync();
        Assert.Equal(result.PurchaseId, header.Id);
        Assert.Single(await context.PurchaseItems.ToListAsync());
        Assert.Single(await context.UserDrinks.ToListAsync());
        Customer customer = await context.Customers.SingleAsync();
        Assert.Equal(55, customer.BonusBalance);
        Assert.Empty(await context.Logs.ToListAsync());

        _output.WriteLine(TestReportTableBuilder.Build("Checkout Audit Failure After Commit Check",
        [
            ("Checkout result", result.IsSuccess.ToString(), "COMMITTED OK"),
            ("Purchase ID", header.Id.ToString(), "PERSISTED OK"),
            ("Customer balance", customer.BonusBalance.ToString(), "55 OK"),
            ("Audit records", "0", "FAILURE ISOLATED OK")
        ]));
    }

    [Fact]
    public async Task PurchaseService_EmployeeMismatch_DeniesCheckout()
    {
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier);
        PurchaseRequest request = new(db.EmployeeId + 1, [new CartItem(db.Espresso, 1)]);

        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal("EMPLOYEE_MISMATCH", result.ErrorCode);
        Assert.Equal(CoreResources.DrinkServiceAccessDenied, result.ErrorMessage);
        await using var context = db.CreateContext();
        Assert.Empty(await context.Purchases.ToListAsync());
        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();
        Assert.Contains(logs, log => log.ActionType == "ErrorPurchaseForbidden" && log.EmployeeId == db.EmployeeId);

        _output.WriteLine(TestReportTableBuilder.Build("Checkout Employee Mismatch Check",
        [
            ("Error code", result.ErrorCode!, "DENIED OK"),
            ("Purchase records", "0", "EMPTY OK"),
            ("Forbidden audit event", "ErrorPurchaseForbidden", "LOGGED OK")
        ]));
    }

    [Fact]
    public async Task PurchaseService_MissingContextFactory_DeniesCheckout()
    {
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier, omitFactory: true);
        PurchaseRequest request = new(db.EmployeeId, [new CartItem(db.Espresso, 1)]);

        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal("PURCHASE_PROCESS_ERROR", result.ErrorCode);
        Assert.Equal(CoreResources.ErrorPurchaseProcessingFailed, result.ErrorMessage);
        await using var context = db.CreateContext();
        Assert.Empty(await context.Purchases.ToListAsync());
        Assert.Empty(await context.PurchaseItems.ToListAsync());

        _output.WriteLine(TestReportTableBuilder.Build("Checkout Missing Context Factory Check",
        [
            ("Checkout result", result.IsSuccess.ToString(), "REJECTED OK"),
            ("Error code", result.ErrorCode!, "EXPECTED OK"),
            ("Purchase headers / items", "0 / 0", "EMPTY OK")
        ]));
    }

    // ==========================================
    // TEST DATABASE (Project-local SQLite database created by EF Core migrations)
    // ==========================================

    private sealed class PurchaseTestDb : IAsyncDisposable
    {
        private readonly EfTestDatabase _database;

        public PurchaseRepository Purchases { get; }
        public PurchaseItemRepository PurchaseItems { get; }
        public UserDrinkRepository UserDrinks { get; }
        public CustomerRepository Customers { get; }
        public LogRepository Logs { get; }
        public IPurchaseService Service { get; }

        public Drink Espresso { get; } = new("Espresso", 2.50m, "Coffee") { Id = 1 };
        public Drink Latte { get; } = new("Latte", 4.00m, "Coffee") { Id = 2 };
        public int CustomerId { get; } = 10;
        public int CardId { get; } = 100;
        public int EmployeeId { get; } = 7;
        public int InitialBonus { get; } = 30;

        private PurchaseTestDb(EfTestDatabase database, UserRole? role,
            CancellationTokenSource? cancelAfterBalanceUpdate, bool omitFactory)
        {
            _database = database;
            var factory = database.Factory;

            Purchases = new PurchaseRepository(factory);
            PurchaseItems = new PurchaseItemRepository(factory);
            UserDrinks = new UserDrinkRepository(factory);
            Customers = new CustomerRepository(factory);
            Logs = new LogRepository(factory);

            EmployeeSession session = new();
            if (role.HasValue)
                session.SetCurrentEmployee(new Employee("Barista", role.Value) { Id = EmployeeId });

            LogService logService = new(Logs, session);
            AuthService authService = new(new EmployeeRepository(factory), logService, session);
            ICustomerRepository serviceCustomers = cancelAfterBalanceUpdate is null
                ? Customers : new CancellingCustomerRepository(Customers, cancelAfterBalanceUpdate);

            Service = new PurchaseService(Purchases, PurchaseItems, UserDrinks,
                new DrinkRepository(factory), new CardRepository(factory), serviceCustomers,
                new BonusService(), authService, logService, omitFactory ? null : new EfTransactionFactory(factory));
        }

        public static async Task<PurchaseTestDb> CreateAsync(UserRole? role,
            CancellationTokenSource? cancelAfterBalanceUpdate = null, bool omitFactory = false)
        {
            EfTestDatabase database = new();
            try
            {
                PurchaseTestDb fixture = new(database, role, cancelAfterBalanceUpdate, omitFactory);
                await using var context = fixture.CreateContext();
                await context.Database.MigrateAsync();

                // Preserve the original fixture data and explicit IDs.
                context.Categories.Add(new CustomerCategory("General", 5m, 0) { Id = 1 });
                context.Employees.Add(new Employee("Barista", role ?? UserRole.Cashier, "unused-hash") { Id = fixture.EmployeeId });
                context.Drinks.AddRange(fixture.Espresso, fixture.Latte);
                context.Customers.Add(new Customer(1, "Test Customer", fixture.InitialBonus,
                    timeStamp: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))
                { Id = fixture.CustomerId });
                context.Cards.Add(new LoyaltyCard(fixture.CustomerId) { Id = fixture.CardId });
                await context.SaveChangesAsync();

                return fixture;
            }
            catch
            {
                // Remove the project-local database even if fixture setup fails.
                database.Dispose();
                throw;
            }
        }

        public CoffeeLoyaltyDbContext CreateContext() => _database.Factory.CreateDbContext();

        public async Task SeedCounterAsync(int drinkId, int quantity)
        {
            await using var context = CreateContext();
            context.UserDrinks.Add(new UserDrink(CardId, drinkId, quantity));
            await context.SaveChangesAsync();
        }

        // Raw SQL is used only to inject a controlled database failure during a test.
        public void ExecuteSql(string sql)
        {
            using var context = CreateContext();
            context.Database.ExecuteSqlRaw(sql);
        }

        public ValueTask DisposeAsync()
        {
            _database.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    // ==========================================
    // CANCELLATION TEST DOUBLE (Cancels after the real final transactional write)
    // ==========================================

    private sealed class CancellingCustomerRepository(
        ICustomerRepository inner, CancellationTokenSource source) : ICustomerRepository
    {
        public Task<IReadOnlyList<Customer>> GetAllAsync(CancellationToken cancellationToken = default) =>
            inner.GetAllAsync(cancellationToken);

        public Task<Customer?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
            inner.GetByIdAsync(id, cancellationToken);

        public Task<Customer?> GetByCardAsync(int cardId, CancellationToken cancellationToken = default) =>
            inner.GetByCardAsync(cardId, cancellationToken);

        public Task<int> AddAsync(Customer customer, CancellationToken cancellationToken = default) =>
            inner.AddAsync(customer, cancellationToken);

        public Task<int> AddAsync(Customer customer, object? transaction, CancellationToken cancellationToken = default) =>
            inner.AddAsync(customer, transaction, cancellationToken);

        public Task<bool> UpdateAsync(Customer customer, CancellationToken cancellationToken = default) =>
            inner.UpdateAsync(customer, cancellationToken);

        public async Task<bool> UpdateAsync(Customer customer, object? transaction, CancellationToken cancellationToken = default)
        {
            // Complete the actual EF Core update and cancel before the service commits.
            bool updated = await inner.UpdateAsync(customer, transaction, cancellationToken);
            Assert.True(updated);
            source.Cancel();
            return updated;
        }

        public Task<bool> SetActiveStatusAsync(int customerId, bool isActive, CancellationToken cancellationToken = default) =>
            inner.SetActiveStatusAsync(customerId, isActive, cancellationToken);
    }
}
