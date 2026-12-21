// Overview of what is checked in this file:
// 1. Saving walk-in and card purchases with generated IDs and all receipt fields.
// 2. Filtering purchase history across active and blocked cards, excluding unrelated purchases,
//    and ordering all receipts by timestamp and ID.
// 3. Returning existing result codes for invalid input, missing IDs, and empty histories.
// 4. Rejecting invalid employee and card foreign keys without changing caller IDs.
// 5. Committing a purchase header and line item in the same external transaction.
// 6. Rolling back a purchase header and line item in the same external transaction.
// 7. Rejecting unsupported and completed transaction objects without writing rows.
// 8. Propagating cancellation without saving a receipt.
// 9. Rolling back a pending header after a related line-item foreign key failure.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.PurchaseRepositoryTests" --logger "console;verbosity=detailed"

using System.Data;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Validation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Tests PurchaseRepository against the actual SQLite schema created by EF Core migrations.
public class PurchaseRepositoryTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    private static readonly DateTime TestTime =
        new(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc);

    // ==========================================
    // CREATE AND READ (Receipt fields and generated IDs)
    // ==========================================

    [Fact]
    public async Task AddAndGetPurchase_PreservesWalkInAndCardReceiptFields()
    {
        await WithDatabaseAsync(async db =>
        {
            // The input IDs must be ignored when a new receipt is inserted.
            const int suppliedId = 999;
            Purchase walkIn = new(db.EmployeeId, 0m, timeStamp: TestTime.AddMinutes(-1))
            { Id = suppliedId };
            Purchase cardPurchase = new(db.EmployeeId, 8.35m, 5, 41,
                db.CardId, TestTime)
            { Id = suppliedId };

            OperationResult<Purchase> addedWalkIn = await db.Repository.AddAsync(walkIn);
            OperationResult<Purchase> addedCard = await db.Repository.AddAsync(cardPurchase);

            Assert.True(addedWalkIn.IsSuccess, addedWalkIn.ErrorMessage);
            Assert.True(addedCard.IsSuccess, addedCard.ErrorMessage);
            Assert.Same(walkIn, addedWalkIn.Value);
            Assert.Same(cardPurchase, addedCard.Value);
            Assert.True(walkIn.Id > 0);
            Assert.True(cardPurchase.Id > walkIn.Id);
            Assert.NotEqual(suppliedId, walkIn.Id);
            Assert.NotEqual(suppliedId, cardPurchase.Id);

            // Reload both receipts using new contexts instead of the original objects.
            Purchase savedWalkIn = RequireValue(await db.Repository.GetByIdAsync(walkIn.Id));
            Purchase savedCard = RequireValue(await db.Repository.GetByIdAsync(cardPurchase.Id));

            Assert.NotSame(walkIn, savedWalkIn);
            Assert.NotSame(cardPurchase, savedCard);
            Assert.Equal(walkIn.Id, savedWalkIn.Id);
            Assert.Equal(db.EmployeeId, savedWalkIn.EmployeeId);
            Assert.Null(savedWalkIn.CardId);
            Assert.Equal(0m, savedWalkIn.TotalAmount);
            Assert.Equal(0, savedWalkIn.BonusesSpent);
            Assert.Equal(0, savedWalkIn.BonusesEarned);
            Assert.Equal(walkIn.TimeStamp, savedWalkIn.TimeStamp);
            Assert.Equal(cardPurchase.Id, savedCard.Id);
            Assert.Equal(db.EmployeeId, savedCard.EmployeeId);
            Assert.Equal(db.CardId, savedCard.CardId);
            Assert.Equal(8.35m, savedCard.TotalAmount);
            Assert.Equal(5, savedCard.BonusesSpent);
            Assert.Equal(41, savedCard.BonusesEarned);
            Assert.Equal(TestTime, savedCard.TimeStamp);
            Assert.Equal(DateTimeKind.Utc, savedCard.TimeStamp.Kind);

            await using var context = db.Factory.CreateDbContext();
            int storedCount = await context.Purchases.CountAsync();
            Assert.Equal(2, storedCount);

            _output.WriteLine(TestReportTableBuilder.Build("Purchase Receipt Persistence Check",
            [
                ("Caller-supplied ID", suppliedId.ToString(), "IGNORED OK"),
                ("Generated walk-in / card IDs", $"{walkIn.Id} / {cardPurchase.Id}", "CREATED OK"),
                ("Walk-in card ID", savedWalkIn.CardId?.ToString() ?? "null", "NULL OK"),
                ("Walk-in total", savedWalkIn.TotalAmount.ToString("0.00"), "ZERO PRESERVED"),
                ("Employee / card ID", $"{savedCard.EmployeeId} / {savedCard.CardId}", "MATCHED OK"),
                ("Card receipt total", savedCard.TotalAmount.ToString("0.00"), "8.35 EXPECTED"),
                ("Bonuses spent / earned", $"{savedCard.BonusesSpent} / {savedCard.BonusesEarned}", "5 / 41 EXPECTED"),
                ("Timestamp", savedCard.TimeStamp.ToString("O"), "UTC PRESERVED"),
                ("Stored receipts", storedCount.ToString(), "2 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // HISTORY QUERIES (Customer cards and chronological listing)
    // ==========================================

    [Fact]
    public async Task GetByCustomer_IncludesBlockedCardsAndPreservesHistoryOrder()
    {
        await WithDatabaseAsync(async db =>
        {
            // Save receipts in an order that differs from their timestamps.
            int newest = (await AddReceiptAsync(db, db.CardId, TestTime.AddMinutes(2))).Id;
            int blocked = (await AddReceiptAsync(db, db.BlockedCardId, TestTime)).Id;
            int sameTime = (await AddReceiptAsync(db, db.CardId, TestTime)).Id;
            int unrelated = (await AddReceiptAsync(db, db.OtherCardId, TestTime.AddMinutes(1))).Id;
            int walkIn = (await AddReceiptAsync(db, null, TestTime.AddMinutes(3))).Id;

            IReadOnlyList<Purchase> history =
                RequireValue(await db.Repository.GetByCustomerAsync(db.CustomerId));
            IReadOnlyList<Purchase> otherHistory =
                RequireValue(await db.Repository.GetByCustomerAsync(db.OtherCustomerId));
            IReadOnlyList<Purchase> missing =
                RequireValue(await db.Repository.GetByCustomerAsync(999999));
            IReadOnlyList<Purchase> all = RequireValue(await db.Repository.GetAllAsync());

            int[] expectedHistory = [newest, sameTime, blocked];
            int[] expectedAll = [walkIn, newest, unrelated, sameTime, blocked];

            Assert.Equal(expectedHistory, history.Select(purchase => purchase.Id).ToArray());
            Assert.Contains(history, purchase => purchase.CardId == db.BlockedCardId);
            Assert.DoesNotContain(history, purchase => purchase.CardId is null);
            Assert.Equal(unrelated, Assert.Single(otherHistory).Id);
            Assert.Empty(missing);
            Assert.Equal(expectedAll, all.Select(purchase => purchase.Id).ToArray());

            _output.WriteLine(TestReportTableBuilder.Build("Purchase History Filter And Order Check",
            [
                ("Expected customer IDs", string.Join(", ", expectedHistory), "NEWEST FIRST"),
                ("Actual customer IDs", string.Join(", ", history.Select(purchase => purchase.Id)), "ORDER MATCHED"),
                ("Blocked-card receipts", history.Count(purchase => purchase.CardId == db.BlockedCardId).ToString(), "1 INCLUDED"),
                ("Other customer receipt", otherHistory[0].Id.ToString(), $"EXPECTED {unrelated}"),
                ("Unknown customer count", missing.Count.ToString(), "EMPTY OK"),
                ("All receipt IDs", string.Join(", ", all.Select(purchase => purchase.Id)), "ORDER MATCHED")
            ]));
        });
    }

    [Fact]
    public async Task InvalidAndMissingInputs_PreserveOperationResultContracts()
    {
        await WithDatabaseAsync(async db =>
        {
            OperationResult<Purchase> nullPurchase = await db.Repository.AddAsync(null!);
            OperationResult<Purchase> invalidId = await db.Repository.GetByIdAsync(0);
            OperationResult<Purchase> missingId = await db.Repository.GetByIdAsync(999999);
            OperationResult<IReadOnlyList<Purchase>> invalidCustomer =
                await db.Repository.GetByCustomerAsync(-1);
            IReadOnlyList<Purchase> noHistory =
                RequireValue(await db.Repository.GetByCustomerAsync(db.CustomerId));
            IReadOnlyList<Purchase> all = RequireValue(await db.Repository.GetAllAsync());

            AssertFailure(nullPurchase, "INVALID_PURCHASE", CoreResources.ValRequiredField);
            AssertFailure(invalidId, "INVALID_ID",
                string.Format(CoreResources.PurchaseResultValPurchaseIdPositive, "purchaseId", 0));
            AssertFailure(missingId, "NOT_FOUND", CoreResources.PurchaseNotFound);
            AssertFailure(invalidCustomer, "INVALID_ID",
                string.Format(CoreResources.PurchaseInvalidCustomerId, -1));
            Assert.Empty(noHistory);
            Assert.Empty(all);

            _output.WriteLine(TestReportTableBuilder.Build("Invalid And Missing Purchase Input Check",
            [
                ("Null purchase", nullPurchase.ErrorCode ?? "none", "REJECTED OK"),
                ("Purchase ID 0", invalidId.ErrorCode ?? "none", "INVALID_ID"),
                ("Unknown receipt ID", missingId.ErrorCode ?? "none", "NOT_FOUND"),
                ("Customer ID -1", invalidCustomer.ErrorCode ?? "none", "INVALID_ID"),
                ("Empty customer history", noHistory.Count.ToString(), "EMPTY OK"),
                ("All receipts", all.Count.ToString(), "EMPTY OK")
            ]));
        });
    }

    // ==========================================
    // DATABASE CONSTRAINTS (Employee and card references)
    // ==========================================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddPurchase_WithUnknownForeignKey_ReturnsDatabaseFailure(bool invalidEmployee)
    {
        await WithDatabaseAsync(async db =>
        {
            const int missingId = 999999;
            const int originalId = 123;

            Purchase purchase = new(
                employeeId: invalidEmployee ? missingId : db.EmployeeId,
                totalAmount: 5.25m,
                cardId: invalidEmployee ? db.CardId : missingId,
                timeStamp: TestTime)
            { Id = originalId };

            OperationResult<Purchase> result = await db.Repository.AddAsync(purchase);

            // The migrated repository must convert SQLite constraint failures into DB_ERROR.
            AssertFailure(result, "DB_ERROR", CoreResources.ErrorDatabaseConnection);
            Assert.Equal(originalId, purchase.Id);
            IReadOnlyList<Purchase> all = RequireValue(await db.Repository.GetAllAsync());
            Assert.Empty(all);

            _output.WriteLine(TestReportTableBuilder.Build("Purchase Foreign Key Rejection Check",
            [
                ("Invalid reference", invalidEmployee ? "Employee" : "Card", "UNKNOWN ID"),
                ("Unknown ID", missingId.ToString(), "REJECTED OK"),
                ("Operation error code", result.ErrorCode ?? "none", "DB_ERROR EXPECTED"),
                ("Resource message matches", (result.ErrorMessage == CoreResources.ErrorDatabaseConnection).ToString(), "TRUE EXPECTED"),
                ("Caller ID after failure", purchase.Id.ToString(), "123 UNCHANGED"),
                ("Stored purchases", all.Count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // EXTERNAL TRANSACTIONS (Atomic receipt persistence)
    // ==========================================

    [Fact]
    public async Task ExternalTransaction_CommitPersistsHeaderAndLineItem()
    {
        await WithDatabaseAsync(async db =>
        {
            Purchase purchase = new(db.EmployeeId, 5.25m, cardId: db.CardId, timeStamp: TestTime);

            // The caller owns an EF Core transaction.
            // Both repositories enlist in the same underlying SQLite transaction.
            await using (var transactionContext = db.Factory.CreateDbContext())
            {
                await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
                var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
                var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

                Purchase saved = RequireValue(await db.Repository.AddAsync(purchase, transaction));
                PurchaseItem item = new(saved.Id, db.DrinkId, 1, 5.25m);
                OperationResult itemResult = await db.Items.AddRangeAsync([item], transaction);

                Assert.True(itemResult.IsSuccess, itemResult.ErrorMessage);
                Assert.Equal(ConnectionState.Open, connection.State);
                Assert.Same(connection, transaction.Connection);

                await efTransaction.CommitAsync();
            }

            Purchase persisted = RequireValue(await db.Repository.GetByIdAsync(purchase.Id));
            PurchaseItem line = Assert.Single(RequireValue(await db.Items.GetByPurchaseIdAsync(purchase.Id)));

            Assert.Equal(5.25m, persisted.TotalAmount);
            Assert.Equal(persisted.Id, line.PurchaseId);
            Assert.Equal(db.DrinkId, line.DrinkId);
            Assert.Equal(1, line.Quantity);
            Assert.Equal(5.25m, line.UnitPrice);

            _output.WriteLine(TestReportTableBuilder.Build("Shared Repository Transaction Commit Check",
            [
                ("Generated purchase ID", persisted.Id.ToString(), "COMMITTED OK"),
                ("Header total", persisted.TotalAmount.ToString("0.00"), "5.25 EXPECTED"),
                ("Receipt item purchase ID", line.PurchaseId.ToString(), "MATCHED OK"),
                ("Item drink / quantity", $"{line.DrinkId} / {line.Quantity}", "MATCHED OK"),
                ("Line item ID", line.Id.ToString(), "COMMITTED OK")
            ]));
        });
    }

    [Fact]
    public async Task ExternalTransaction_RollbackRemovesHeaderAndLineItem()
    {
        await WithDatabaseAsync(async db =>
        {
            Purchase purchase = new(db.EmployeeId, 5.25m, cardId: db.CardId, timeStamp: TestTime);
            int pendingItemId;

            await using (var transactionContext = db.Factory.CreateDbContext())
            {
                await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
                var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
                var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

                Purchase saved = RequireValue(await db.Repository.AddAsync(purchase, transaction));
                PurchaseItem item = new(saved.Id, db.DrinkId, 1, 5.25m);
                OperationResult result = await db.Items.AddRangeAsync([item], transaction);
                Assert.True(result.IsSuccess, result.ErrorMessage);

                pendingItemId = item.Id;
                Assert.True(saved.Id > 0);
                Assert.True(pendingItemId > 0);
                Assert.Same(connection, transaction.Connection);

                await efTransaction.RollbackAsync();
            }

            OperationResult<Purchase> missing = await db.Repository.GetByIdAsync(purchase.Id);
            IReadOnlyList<Purchase> all = RequireValue(await db.Repository.GetAllAsync());
            await using var context = db.Factory.CreateDbContext();
            int itemCount = await context.PurchaseItems.CountAsync();

            AssertFailure(missing, "NOT_FOUND", CoreResources.PurchaseNotFound);
            Assert.Empty(all);
            Assert.Equal(0, itemCount);

            _output.WriteLine(TestReportTableBuilder.Build("Shared Repository Transaction Rollback Check",
            [
                ("Pending purchase ID", purchase.Id.ToString(), "GENERATED BEFORE ROLLBACK"),
                ("Pending item ID", pendingItemId.ToString(), "GENERATED BEFORE ROLLBACK"),
                ("Purchase lookup after rollback", missing.ErrorCode ?? "none", "NOT_FOUND"),
                ("Remaining purchases", all.Count.ToString(), "0 EXPECTED"),
                ("Remaining receipt items", itemCount.ToString(), "0 EXPECTED")
            ]));
        });
    }

    [Fact]
    public async Task InvalidTransactions_AreRejectedWithoutSaving()
    {
        await WithDatabaseAsync(async db =>
        {
            Purchase purchase = new(db.EmployeeId, 2.50m, timeStamp: TestTime) { Id = 123 };
            OperationResult<Purchase> wrongType = await db.Repository.AddAsync(purchase, new object());

            await using var transactionContext = db.Factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var completed = (SqliteTransaction)efTransaction.GetDbTransaction();
            await efTransaction.CommitAsync();

            OperationResult<Purchase> closed = await db.Repository.AddAsync(purchase, completed);

            AssertFailure(wrongType, "INVALID_TRANSACTION", CoreResources.PurchaseExternalTransactionInvalid);
            AssertFailure(closed, "INVALID_TRANSACTION", CoreResources.PurchaseExternalTransactionInvalid);
            Assert.Equal(123, purchase.Id);
            IReadOnlyList<Purchase> all = RequireValue(await db.Repository.GetAllAsync());
            Assert.Empty(all);

            _output.WriteLine(TestReportTableBuilder.Build("Invalid Purchase Transaction Check",
            [
                ("Unsupported transaction", wrongType.ErrorCode ?? "none", "REJECTED OK"),
                ("Completed transaction", closed.ErrorCode ?? "none", "REJECTED OK"),
                ("Caller ID", purchase.Id.ToString(), "123 UNCHANGED"),
                ("Stored purchases", all.Count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    [Fact]
    public async Task ExternalTransaction_ItemFailureAllowsCallerToRollBackHeader()
    {
        await WithDatabaseAsync(async db =>
        {
            Purchase purchase = new(db.EmployeeId, 5.25m, cardId: db.CardId, timeStamp: TestTime);
            OperationResult itemFailure;

            await using (var transactionContext = db.Factory.CreateDbContext())
            {
                await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
                var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
                var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

                Purchase saved = RequireValue(await db.Repository.AddAsync(purchase, transaction));

                // A line item referencing an unknown drink must fail its foreign key check.
                PurchaseItem invalidItem = new(saved.Id, 999999, 1, 5.25m);
                itemFailure = await db.Items.AddRangeAsync([invalidItem], transaction);
                Assert.True(itemFailure.IsFailure);
                Assert.Equal("DB_ERROR", itemFailure.ErrorCode);
                Assert.Same(connection, transaction.Connection);

                // Checkout owns rollback; the EF Core repository must not commit independently.
                await efTransaction.RollbackAsync();
            }

            IReadOnlyList<Purchase> all = RequireValue(await db.Repository.GetAllAsync());
            await using var context = db.Factory.CreateDbContext();
            int itemCount = await context.PurchaseItems.CountAsync();

            Assert.Empty(all);
            Assert.Equal(0, itemCount);

            _output.WriteLine(TestReportTableBuilder.Build("Purchase Rollback After Item Failure Check",
            [
                ("Pending header ID", purchase.Id.ToString(), "CREATED IN TRANSACTION"),
                ("Unknown drink ID", "999999", "FK REJECTED"),
                ("Item error code", itemFailure.ErrorCode ?? "none", "DB_ERROR"),
                ("Remaining headers", all.Count.ToString(), "0 EXPECTED"),
                ("Remaining line items", itemCount.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // CANCELLATION (Do not convert cancellation into an error result)
    // ==========================================

    [Fact]
    public async Task CancelledOperation_PropagatesCancellationAndDoesNotSave()
    {
        await WithDatabaseAsync(async db =>
        {
            using CancellationTokenSource source = new();
            source.Cancel();

            Purchase purchase = new(db.EmployeeId, 2.50m, timeStamp: TestTime) { Id = 123 };
            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => db.Repository.AddAsync(purchase, cancellationToken: source.Token));

            Assert.Equal(123, purchase.Id);
            IReadOnlyList<Purchase> all = RequireValue(await db.Repository.GetAllAsync());
            Assert.Empty(all);

            _output.WriteLine(TestReportTableBuilder.Build("Purchase Cancellation Check",
            [
                ("Cancellation requested", source.IsCancellationRequested.ToString(), "TRUE EXPECTED"),
                ("Exception", cancelled.GetType().Name, "CANCELLATION PROPAGATED"),
                ("Caller ID", purchase.Id.ToString(), "123 UNCHANGED"),
                ("Stored purchases", all.Count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // TEST HELPERS (Result checks and migrated SQLite database)
    // ==========================================

    private static T RequireValue<T>(OperationResult<T> result) where T : class
    {
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.NotNull(result.Value);
        return result.Value!;
    }

    private static void AssertFailure<T>(OperationResult<T> result, string code, string message)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(message, result.ErrorMessage);
        Assert.Null(result.Value);
    }

    private static async Task<Purchase> AddReceiptAsync(
        PurchaseTestData db, int? cardId, DateTime timestamp)
    {
        Purchase purchase = new(db.EmployeeId, 2.50m, cardId: cardId, timeStamp: timestamp);
        return RequireValue(await db.Repository.AddAsync(purchase));
    }

    private static async Task WithDatabaseAsync(Func<PurchaseTestData, Task> test)
    {
        using var database = new EfTestDatabase();

        // Apply real EF Core migrations and seed the required related entities.
        await using var context = database.Factory.CreateDbContext();
        await context.Database.MigrateAsync();

        CustomerCategory category = new("Test category");
        Employee employee = new("Test cashier", UserRole.Cashier,
            PasswordHasher.HashPassword("Test-only-password"));
        Drink drink = new("Test drink", 5.25m, "Coffee");

        context.Categories.Add(category);
        context.Employees.Add(employee);
        context.Drinks.Add(drink);
        await context.SaveChangesAsync();

        Customer owner = new(category.Id, "Card owner");
        Customer other = new(category.Id, "Other customer");
        context.Customers.AddRange(owner, other);
        await context.SaveChangesAsync();

        LoyaltyCard active = new(owner.Id);
        LoyaltyCard blocked = new(owner.Id, false);
        LoyaltyCard otherCard = new(other.Id);
        context.Cards.AddRange(active, blocked, otherCard);
        await context.SaveChangesAsync();

        var data = new PurchaseTestData(
            database.Factory,
            new PurchaseRepository(database.Factory),
            new PurchaseItemRepository(database.Factory),
            employee.Id,
            owner.Id,
            other.Id,
            active.Id,
            blocked.Id,
            otherCard.Id,
            drink.Id);

        await test(data);
    }

    private sealed record PurchaseTestData(
        CoffeeLoyaltyDbContextFactory Factory,
        PurchaseRepository Repository,
        PurchaseItemRepository Items,
        int EmployeeId,
        int CustomerId,
        int OtherCustomerId,
        int CardId,
        int BlockedCardId,
        int OtherCardId,
        int DrinkId);
}
