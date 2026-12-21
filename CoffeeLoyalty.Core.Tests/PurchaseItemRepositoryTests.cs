// Overview of what is checked in this file:
// 1. Saving a single item with a generated ID and preserving its historical unit price.
// 2. Saving a batch in ID order, enumerating the collection once, and filtering by receipt.
// 3. Rejecting invalid items, collections, and receipt IDs with existing result codes.
// 4. Rejecting unknown purchase and drink foreign keys without changing caller IDs.
// 5. Rolling back an entire standalone batch when one line item is invalid.
// 6. Committing a new receipt header and multiple line items in one external transaction.
// 7. Rolling back a new header and multiple items in one external transaction.
// 8. Rolling back a failed batch to a savepoint without committing the caller's transaction.
// 9. Rejecting unsupported or completed transactions for both insert methods.
// 10. Propagating cancellation without inserting rows.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.PurchaseItemRepositoryTests" --logger "console;verbosity=detailed"

using System.Data;
using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Validation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Tests receipt line items against the SQLite schema created by EF Core migrations.
public class PurchaseItemRepositoryTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    private static readonly DateTime TestTime =
        new(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc);

    // ==========================================
    // CREATE AND READ (Generated ID and historical price)
    // ==========================================

    [Fact]
    public async Task AddItem_PreservesReceiptFieldsAndHistoricalPrice()
    {
        await WithDatabaseAsync(async db =>
        {
            const int suppliedId = 999;
            PurchaseItem item = new(db.PurchaseId, db.DrinkId, 3, 2.35m)
            { Id = suppliedId };

            OperationResult<PurchaseItem> added = await db.Items.AddAsync(item);
            Assert.Same(item, RequireValue(added));
            Assert.True(item.Id > 0);
            Assert.NotEqual(suppliedId, item.Id);

            PurchaseItem saved = Assert.Single(
                RequireValue(await db.Items.GetByPurchaseIdAsync(db.PurchaseId)));

            Assert.NotSame(item, saved);
            Assert.Equal(item.Id, saved.Id);
            Assert.Equal(db.PurchaseId, saved.PurchaseId);
            Assert.Equal(db.DrinkId, saved.DrinkId);
            Assert.Equal(3, saved.Quantity);
            Assert.Equal(2.35m, saved.UnitPrice);

            // The product's current menu price must not replace the historical receipt price.
            await using var context = db.Factory.CreateDbContext();
            Drink drink = await context.Drinks.SingleAsync(d => d.Id == db.DrinkId);
            Assert.Equal(5.25m, drink.DrinkPrice);
            Assert.NotEqual(drink.DrinkPrice, saved.UnitPrice);

            _output.WriteLine(TestReportTableBuilder.Build("Receipt Item Persistence Check",
            [
                ("Caller-supplied ID", suppliedId.ToString(), "IGNORED OK"),
                ("Generated item ID", saved.Id.ToString(), "CREATED OK"),
                ("Purchase / drink ID", $"{saved.PurchaseId} / {saved.DrinkId}", "MATCHED OK"),
                ("Quantity", saved.Quantity.ToString(), "3 EXPECTED"),
                ("Historical unit price", saved.UnitPrice.ToString("0.00"), "2.35 PRESERVED"),
                ("Current menu price", drink.DrinkPrice.ToString("0.00"), "5.25 UNCHANGED")
            ]));
        });
    }

    [Fact]
    public async Task AddRange_PreservesGeneratedIdOrderAndFiltersByReceipt()
    {
        await WithDatabaseAsync(async db =>
        {
            PurchaseItem unrelated = new(db.OtherPurchaseId, db.DrinkId, 1, 5.25m);
            Assert.True((await db.Items.AddAsync(unrelated)).IsSuccess);

            PurchaseItem first = new(db.PurchaseId, db.OtherDrinkId, 2, 3.10m) { Id = 999 };
            PurchaseItem second = new(db.PurchaseId, db.DrinkId, 1, 0m) { Id = 999 };
            int enumerated = 0;

            // Check that the input sequence is materialized just once.
            IEnumerable<PurchaseItem> Input()
            {
                foreach (PurchaseItem item in new[] { first, second })
                {
                    enumerated++;
                    yield return item;
                }
            }

            OperationResult result = await db.Items.AddRangeAsync(Input());
            Assert.True(result.IsSuccess, result.ErrorMessage);

            IReadOnlyList<PurchaseItem> saved =
                RequireValue(await db.Items.GetByPurchaseIdAsync(db.PurchaseId));
            IReadOnlyList<PurchaseItem> other =
                RequireValue(await db.Items.GetByPurchaseIdAsync(db.OtherPurchaseId));

            Assert.Equal(2, enumerated);
            Assert.True(first.Id > unrelated.Id);
            Assert.True(second.Id > first.Id);
            Assert.NotEqual(999, first.Id);
            Assert.NotEqual(999, second.Id);
            Assert.Equal(new[] { first.Id, second.Id }, saved.Select(item => item.Id).ToArray());
            Assert.Equal(db.OtherDrinkId, saved[0].DrinkId);
            Assert.Equal(db.DrinkId, saved[1].DrinkId);
            Assert.Equal(2, saved[0].Quantity);
            Assert.Equal(1, saved[1].Quantity);
            Assert.Equal(3.10m, saved[0].UnitPrice);
            Assert.Equal(0m, saved[1].UnitPrice);
            Assert.Equal(unrelated.Id, Assert.Single(other).Id);

            _output.WriteLine(TestReportTableBuilder.Build("Receipt Item Batch And Order Check",
            [
                ("Elements enumerated", enumerated.ToString(), "2, ONCE EACH"),
                ("Generated item IDs", $"{first.Id}, {second.Id}", "CREATED OK"),
                ("Returned item IDs", string.Join(", ", saved.Select(item => item.Id)), "ORDER MATCHED"),
                ("Quantities", $"{saved[0].Quantity} / {saved[1].Quantity}", "2 / 1 EXPECTED"),
                ("Unit prices", $"{saved[0].UnitPrice:0.00} / {saved[1].UnitPrice:0.00}", "3.10 / 0.00 EXPECTED"),
                ("Other receipt item ID", other[0].Id.ToString(), $"EXPECTED {unrelated.Id}")
            ]));
        });
    }

    // ==========================================
    // VALIDATION (Invalid input and empty lookup results)
    // ==========================================

    [Fact]
    public async Task InvalidInput_PreservesExistingResultCodes()
    {
        await WithDatabaseAsync(async db =>
        {
            PurchaseItem valid = new(db.PurchaseId, db.DrinkId, 1, 5.25m) { Id = 123 };

            OperationResult<PurchaseItem> nullItem = await db.Items.AddAsync(null!);
            OperationResult nullBatch = await db.Items.AddRangeAsync(null!);
            OperationResult emptyBatch = await db.Items.AddRangeAsync([]);
            OperationResult nullEntry = await db.Items.AddRangeAsync([valid, null!]);
            OperationResult<IReadOnlyList<PurchaseItem>> invalidId =
                await db.Items.GetByPurchaseIdAsync(0);
            IReadOnlyList<PurchaseItem> missing =
                RequireValue(await db.Items.GetByPurchaseIdAsync(999999));

            AssertFailure(nullItem, "INVALID_PURCHASE_ITEM", CoreResources.ValRequiredField);
            AssertFailure(nullBatch, "INVALID_PURCHASE_ITEMS", CoreResources.ValRequiredField);
            AssertFailure(emptyBatch, "EMPTY_PURCHASE_ITEMS", CoreResources.PurchaseItemCollectionEmpty);
            AssertFailure(nullEntry, "INVALID_PURCHASE_ITEM", CoreResources.ValRequiredField);
            AssertFailure(invalidId, "INVALID_ID",
                string.Format(CoreResources.PurchaseItemValPurchaseIdPositive, "purchaseId", 0));
            Assert.Empty(missing);
            Assert.Equal(123, valid.Id);

            int count = await CountItemsAsync(db);
            Assert.Equal(0, count);

            _output.WriteLine(TestReportTableBuilder.Build("Receipt Item Validation Check",
            [
                ("Null single item", nullItem.ErrorCode ?? "none", "REJECTED OK"),
                ("Null batch", nullBatch.ErrorCode ?? "none", "REJECTED OK"),
                ("Empty batch", emptyBatch.ErrorCode ?? "none", "REJECTED OK"),
                ("Batch with null entry", nullEntry.ErrorCode ?? "none", "REJECTED OK"),
                ("Purchase ID 0", invalidId.ErrorCode ?? "none", "INVALID_ID"),
                ("Unknown purchase items", missing.Count.ToString(), "EMPTY OK"),
                ("Stored items", count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // FOREIGN KEYS (Purchase and drink references)
    // ==========================================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddItem_WithUnknownForeignKey_ReturnsDatabaseFailure(bool invalidPurchase)
    {
        await WithDatabaseAsync(async db =>
        {
            const int unknown = 999999;
            PurchaseItem item = new(
                invalidPurchase ? unknown : db.PurchaseId,
                invalidPurchase ? db.DrinkId : unknown,
                1, 5.25m)
            { Id = 123 };

            OperationResult<PurchaseItem> result = await db.Items.AddAsync(item);
            AssertFailure(result, "DB_ERROR", CoreResources.ErrorDatabaseConnection);
            Assert.Equal(123, item.Id);

            int count = await CountItemsAsync(db);
            Assert.Equal(0, count);

            _output.WriteLine(TestReportTableBuilder.Build("Receipt Item Foreign Key Check",
            [
                ("Invalid reference", invalidPurchase ? "Purchase" : "Drink", "UNKNOWN ID"),
                ("Unknown ID", unknown.ToString(), "REJECTED OK"),
                ("Error code", result.ErrorCode ?? "none", "DB_ERROR EXPECTED"),
                ("Caller ID", item.Id.ToString(), "123 UNCHANGED"),
                ("Stored items", count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // BATCH ATOMICITY (Standalone transactions)
    // ==========================================

    [Fact]
    public async Task AddRange_FailureRollsBackWholeBatchAndLeavesExistingItems()
    {
        await WithDatabaseAsync(async db =>
        {
            PurchaseItem existing = new(db.PurchaseId, db.DrinkId, 1, 5.25m);
            Assert.True((await db.Items.AddAsync(existing)).IsSuccess);

            PurchaseItem valid = new(db.PurchaseId, db.OtherDrinkId, 2, 3.10m) { Id = 123 };
            PurchaseItem invalid = new(db.PurchaseId, 999999, 1, 1m) { Id = 456 };

            OperationResult result = await db.Items.AddRangeAsync([valid, invalid]);
            AssertFailure(result, "DB_ERROR", CoreResources.ErrorDatabaseConnection);
            Assert.Equal(123, valid.Id);
            Assert.Equal(456, invalid.Id);

            IReadOnlyList<PurchaseItem> saved =
                RequireValue(await db.Items.GetByPurchaseIdAsync(db.PurchaseId));
            Assert.Equal(existing.Id, Assert.Single(saved).Id);
            Assert.Equal(1, await CountItemsAsync(db));

            _output.WriteLine(TestReportTableBuilder.Build("Standalone Batch Rollback Check",
            [
                ("Batch error code", result.ErrorCode ?? "none", "DB_ERROR"),
                ("Valid item caller ID", valid.Id.ToString(), "123 UNCHANGED"),
                ("Invalid item caller ID", invalid.Id.ToString(), "456 UNCHANGED"),
                ("Previously saved item ID", saved[0].Id.ToString(), $"EXPECTED {existing.Id}"),
                ("Items after failed batch", saved.Count.ToString(), "1, NO PARTIAL INSERT")
            ]));
        });
    }

    // ==========================================
    // EXTERNAL TRANSACTIONS (Commit, rollback, and savepoints)
    // ==========================================

    [Fact]
    public async Task ExternalTransaction_CommitPersistsNewHeaderAndBatch()
    {
        await WithDatabaseAsync(async db =>
        {
            Purchase header = new(db.EmployeeId, 13.60m, timeStamp: TestTime);
            PurchaseItem[] batch;

            await using (SqliteConnection connection = db.ConnectionFactory.OpenConnection())
            {
                await using SqliteTransaction transaction = connection.BeginTransaction();

                RequireValue(await db.Purchases.AddAsync(header, transaction));
                batch =
                [
                    new(header.Id, db.DrinkId, 2, 5.25m),
                    new(header.Id, db.OtherDrinkId, 1, 3.10m)
                ];

                OperationResult result = await db.Items.AddRangeAsync(batch, transaction);
                Assert.True(result.IsSuccess, result.ErrorMessage);
                Assert.Equal(ConnectionState.Open, connection.State);
                Assert.Same(connection, transaction.Connection);
                Assert.All(batch, item => Assert.True(item.Id > 0));

                await transaction.CommitAsync();
            }

            Purchase storedHeader = RequireValue(await db.Purchases.GetByIdAsync(header.Id));
            IReadOnlyList<PurchaseItem> storedItems =
                RequireValue(await db.Items.GetByPurchaseIdAsync(header.Id));

            Assert.Equal(13.60m, storedHeader.TotalAmount);
            Assert.Equal(batch.Select(item => item.Id).ToArray(),
                storedItems.Select(item => item.Id).ToArray());
            Assert.Equal(2, await CountItemsAsync(db));

            _output.WriteLine(TestReportTableBuilder.Build("Receipt Batch Commit Check",
            [
                ("Committed header ID", storedHeader.Id.ToString(), "COMMITTED OK"),
                ("Header total", storedHeader.TotalAmount.ToString("0.00"), "13.60 EXPECTED"),
                ("Committed item IDs", string.Join(", ", storedItems.Select(item => item.Id)), "COMMITTED OK"),
                ("Total line items", storedItems.Count.ToString(), "2 EXPECTED")
            ]));
        });
    }

    [Fact]
    public async Task ExternalTransaction_RollbackRemovesNewHeaderAndBatch()
    {
        await WithDatabaseAsync(async db =>
        {
            Purchase header = new(db.EmployeeId, 8.35m, timeStamp: TestTime);
            int[] pendingIds;

            await using (SqliteConnection connection = db.ConnectionFactory.OpenConnection())
            {
                await using SqliteTransaction transaction = connection.BeginTransaction();

                RequireValue(await db.Purchases.AddAsync(header, transaction));
                PurchaseItem[] batch =
                [
                    new(header.Id, db.DrinkId, 1, 5.25m),
                    new(header.Id, db.OtherDrinkId, 1, 3.10m)
                ];

                OperationResult result = await db.Items.AddRangeAsync(batch, transaction);
                Assert.True(result.IsSuccess, result.ErrorMessage);
                pendingIds = batch.Select(item => item.Id).ToArray();
                Assert.All(pendingIds, id => Assert.True(id > 0));
                Assert.Same(connection, transaction.Connection);

                await transaction.RollbackAsync();
            }

            OperationResult<Purchase> missing = await db.Purchases.GetByIdAsync(header.Id);
            IReadOnlyList<PurchaseItem> items =
                RequireValue(await db.Items.GetByPurchaseIdAsync(header.Id));
            int storedCount = await CountItemsAsync(db);

            AssertFailure(missing, "NOT_FOUND", CoreResources.PurchaseNotFound);
            Assert.Empty(items);
            Assert.Equal(0, storedCount);

            _output.WriteLine(TestReportTableBuilder.Build("Receipt Batch External Rollback Check",
            [
                ("Pending header ID", header.Id.ToString(), "CREATED BEFORE ROLLBACK"),
                ("Pending item IDs", string.Join(", ", pendingIds), "CREATED BEFORE ROLLBACK"),
                ("Header after rollback", missing.ErrorCode ?? "none", "NOT_FOUND"),
                ("Remaining line items", storedCount.ToString(), "0 EXPECTED")
            ]));
        });
    }

    [Fact]
    public async Task ExternalTransaction_FailedBatchRollsBackOnlyBatchBeforeCallerRollback()
    {
        await WithDatabaseAsync(async db =>
        {
            Purchase header = new(db.EmployeeId, 8.35m, timeStamp: TestTime);
            int priorCount;
            int afterFailure;

            await using (SqliteConnection connection = db.ConnectionFactory.OpenConnection())
            {
                await using SqliteTransaction transaction = connection.BeginTransaction();

                RequireValue(await db.Purchases.AddAsync(header, transaction));

                // Save one valid item before attempting the batch that will fail.
                PurchaseItem priorItem = new(header.Id, db.DrinkId, 1, 5.25m);
                RequireValue(await db.Items.AddAsync(priorItem, transaction));
                priorCount = await CountItemsInTransactionAsync(connection, transaction, header.Id);
                Assert.Equal(1, priorCount);

                PurchaseItem valid = new(header.Id, db.OtherDrinkId, 1, 3.10m) { Id = 123 };
                PurchaseItem invalid = new(header.Id, 999999, 1, 1m) { Id = 456 };

                OperationResult result = await db.Items.AddRangeAsync([valid, invalid], transaction);
                AssertFailure(result, "DB_ERROR", CoreResources.ErrorDatabaseConnection);
                Assert.Equal(123, valid.Id);
                Assert.Equal(456, invalid.Id);
                Assert.Same(connection, transaction.Connection);

                // Inspect pending rows inside the caller's transaction, before its final rollback.
                // EF Core must roll back only the failed SaveChanges batch to its savepoint.
                afterFailure = await CountItemsInTransactionAsync(connection, transaction, header.Id);
                Assert.Equal(1, afterFailure);

                await transaction.RollbackAsync();
            }

            OperationResult<Purchase> missing = await db.Purchases.GetByIdAsync(header.Id);
            AssertFailure(missing, "NOT_FOUND", CoreResources.PurchaseNotFound);
            int finalCount = await CountItemsAsync(db);
            Assert.Equal(0, finalCount);

            _output.WriteLine(TestReportTableBuilder.Build("Receipt Batch Savepoint Check",
            [
                ("Pending header ID", header.Id.ToString(), "CREATED IN TRANSACTION"),
                ("Pending items before batch", priorCount.ToString(), "1 EXPECTED"),
                ("Pending items after batch failure", afterFailure.ToString(), "1, NO PARTIAL INSERT"),
                ("Header after caller rollback", missing.ErrorCode ?? "none", "NOT_FOUND"),
                ("Items after caller rollback", finalCount.ToString(), "0 EXPECTED")
            ]));
        });
    }

    [Fact]
    public async Task InvalidTransactions_AreRejectedForSingleAndBatchInsert()
    {
        await WithDatabaseAsync(async db =>
        {
            PurchaseItem item = new(db.PurchaseId, db.DrinkId, 1, 5.25m) { Id = 123 };
            object invalid = new();

            OperationResult<PurchaseItem> wrongSingle = await db.Items.AddAsync(item, invalid);
            OperationResult wrongBatch = await db.Items.AddRangeAsync([item], invalid);

            await using SqliteConnection connection = db.ConnectionFactory.OpenConnection();
            await using SqliteTransaction completed = connection.BeginTransaction();
            await completed.CommitAsync();

            OperationResult<PurchaseItem> closedSingle = await db.Items.AddAsync(item, completed);
            OperationResult closedBatch = await db.Items.AddRangeAsync([item], completed);

            foreach (OperationResult result in new OperationResult[]
                { wrongSingle, wrongBatch, closedSingle, closedBatch })
            {
                AssertFailure(result, "INVALID_TRANSACTION", CoreResources.PurchaseItemExternalTransactionInvalid);
            }

            Assert.Null(wrongSingle.Value);
            Assert.Null(closedSingle.Value);
            Assert.Equal(123, item.Id);
            int count = await CountItemsAsync(db);
            Assert.Equal(0, count);

            _output.WriteLine(TestReportTableBuilder.Build("Invalid Receipt Item Transaction Check",
            [
                ("Wrong transaction / single", wrongSingle.ErrorCode ?? "none", "REJECTED OK"),
                ("Wrong transaction / batch", wrongBatch.ErrorCode ?? "none", "REJECTED OK"),
                ("Completed transaction / single", closedSingle.ErrorCode ?? "none", "REJECTED OK"),
                ("Completed transaction / batch", closedBatch.ErrorCode ?? "none", "REJECTED OK"),
                ("Caller ID", item.Id.ToString(), "123 UNCHANGED"),
                ("Stored items", count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // CANCELLATION (Do not save cancelled requests)
    // ==========================================

    [Fact]
    public async Task CancelledInserts_PropagateCancellationAndLeaveNoItems()
    {
        await WithDatabaseAsync(async db =>
        {
            using CancellationTokenSource source = new();
            source.Cancel();

            PurchaseItem item = new(db.PurchaseId, db.DrinkId, 1, 5.25m) { Id = 123 };
            OperationCanceledException single = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => db.Items.AddAsync(item, cancellationToken: source.Token));
            OperationCanceledException batch = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => db.Items.AddRangeAsync([item], cancellationToken: source.Token));

            Assert.Equal(123, item.Id);
            int count = await CountItemsAsync(db);
            Assert.Equal(0, count);

            _output.WriteLine(TestReportTableBuilder.Build("Receipt Item Cancellation Check",
            [
                ("Single insert exception", single.GetType().Name, "CANCELLED OK"),
                ("Batch insert exception", batch.GetType().Name, "CANCELLED OK"),
                ("Caller ID", item.Id.ToString(), "123 UNCHANGED"),
                ("Remaining items", count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // TEST HELPERS (Real migrations and transaction inspection)
    // ==========================================

    private static T RequireValue<T>(OperationResult<T> result) where T : class
    {
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.NotNull(result.Value);
        return result.Value!;
    }

    private static void AssertFailure(OperationResult result, string code, string message)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(message, result.ErrorMessage);
    }

    private static async Task<int> CountItemsAsync(ItemTestData db)
    {
        await using var context = db.Factory.CreateDbContext();
        return await context.PurchaseItems.CountAsync();
    }

    // Use the same transaction to check uncommitted rows without taking ownership.
    private static async Task<int> CountItemsInTransactionAsync(
        SqliteConnection connection, SqliteTransaction transaction, int purchaseId)
    {
        DbContextOptions<CoffeeLoyaltyDbContext> options =
            new DbContextOptionsBuilder<CoffeeLoyaltyDbContext>()
                .UseSqlite(connection, contextOwnsConnection: false)
                .Options;

        await using var context = new CoffeeLoyaltyDbContext(options);
        await context.Database.UseTransactionAsync(transaction);
        return await context.PurchaseItems.CountAsync(item => item.PurchaseId == purchaseId);
    }

    private static async Task WithDatabaseAsync(Func<ItemTestData, Task> test)
    {
        using var database = new EfTestDatabase();

        await using var context = database.Factory.CreateDbContext();
        await context.Database.MigrateAsync();

        // Seed employees and drinks without hardcoding generated IDs.
        Employee employee = new("Test cashier", UserRole.Cashier,
            PasswordHasher.HashPassword("Test-only-password"));
        Drink drink = new("Test drink", 5.25m, "Coffee");
        Drink otherDrink = new("Other test drink", 3.10m, "Coffee");

        context.Employees.Add(employee);
        context.Drinks.AddRange(drink, otherDrink);
        await context.SaveChangesAsync();

        Purchase purchase = new(employee.Id, 10m, timeStamp: TestTime);
        Purchase otherPurchase = new(employee.Id, 5.25m, timeStamp: TestTime);

        context.Purchases.AddRange(purchase, otherPurchase);
        await context.SaveChangesAsync();

        var data = new ItemTestData(
            database.Factory,
            new SqliteConnectionFactory(database.DatabasePath),
            new PurchaseRepository(database.Factory),
            new PurchaseItemRepository(database.Factory),
            employee.Id,
            purchase.Id,
            otherPurchase.Id,
            drink.Id,
            otherDrink.Id);

        await test(data);
    }

    private sealed record ItemTestData(
        CoffeeLoyaltyDbContextFactory Factory,
        SqliteConnectionFactory ConnectionFactory,
        PurchaseRepository Purchases,
        PurchaseItemRepository Items,
        int EmployeeId,
        int PurchaseId,
        int OtherPurchaseId,
        int DrinkId,
        int OtherDrinkId);
}
