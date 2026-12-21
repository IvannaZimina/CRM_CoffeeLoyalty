// Overview of what is checked in this file:
// 1. Inserting a new counter and incrementing it without creating duplicate rows.
// 2. Keeping counters separate by card and drink, including blocked cards in customer history.
// 3. Rejecting invalid card IDs, drink IDs, quantity deltas, and customer IDs.
// 4. Rejecting unknown card and drink foreign keys through the existing DB_ERROR contract.
// 5. Committing counter changes with a receipt header and item in one transaction.
// 6. Rolling back both new and incremented counters together with a receipt.
// 7. Rolling back pending counter changes after a foreign key failure.
// 8. Rejecting unsupported and completed transactions.
// 9. Propagating cancellation without changing stored counters.
// 10. Preventing quantities outside the Int32 model range.
// 11. Preserving every increment during concurrent requests for the same card/drink pair.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.UserDrinkRepositoryTests" --logger "console;verbosity=detailed"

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

// Tests UserDrinkRepository against the SQLite schema created by EF Core migrations.
public class UserDrinkRepositoryTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    private static readonly DateTime TestTime =
        new(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc);

    // ==========================================
    // UPSERT OPERATIONS (Creation and increment)
    // ==========================================

    [Fact]
    public async Task UpsertQuantity_InsertsAndIncrementsSameCounter()
    {
        await WithDatabaseAsync(async db =>
        {
            UserDrink first = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 2));
            UserDrink second = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 3));

            IReadOnlyList<UserDrink> history =
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.CustomerId));
            UserDrink saved = Assert.Single(history);

            Assert.True(first.Id > 0);
            Assert.Equal(2, first.Quantity);
            Assert.Equal(first.Id, second.Id);
            Assert.Equal(first.Id, saved.Id);
            Assert.Equal(db.CardId, saved.CardId);
            Assert.Equal(db.DrinkId, saved.DrinkId);
            Assert.Equal(5, second.Quantity);
            Assert.Equal(5, saved.Quantity);
            Assert.Equal(1, await CountCountersAsync(db));

            _output.WriteLine(TestReportTableBuilder.Build("Drink Counter Insert And Increment Check",
            [
                ("Generated counter ID", first.Id.ToString(), "CREATED OK"),
                ("ID after increment", second.Id.ToString(), "SAME ID"),
                ("Card / drink ID", $"{saved.CardId} / {saved.DrinkId}", "MATCHED OK"),
                ("Initial quantity", first.Quantity.ToString(), "2 EXPECTED"),
                ("Quantity after +3", second.Quantity.ToString(), "5 EXPECTED"),
                ("Saved counter rows", history.Count.ToString(), "1, NO DUPLICATE")
            ]));
        });
    }

    // ==========================================
    // CUSTOMER HISTORY (Card isolation and ordering)
    // ==========================================

    [Fact]
    public async Task GetByCustomer_IncludesBlockedCardsAndPreservesCounterOrdering()
    {
        await WithDatabaseAsync(async db =>
        {
            UserDrink secondDrink = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.CardId, db.OtherDrinkId, 5));
            UserDrink firstDrink = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 5));
            UserDrink blocked = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.BlockedCardId, db.DrinkId, 8));
            UserDrink unrelated = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.OtherCardId, db.DrinkId, 20));

            IReadOnlyList<UserDrink> history =
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.CustomerId));
            IReadOnlyList<UserDrink> other =
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.OtherCustomerId));
            IReadOnlyList<UserDrink> missing =
                RequireValue(await db.Repository.GetByCustomerIdAsync(999999));

            // Quantity DESC, then drink ID ASC; records remain separate across cards.
            int[] tiedIds = new[] { firstDrink, secondDrink }
                .OrderBy(counter => counter.DrinkId)
                .Select(counter => counter.Id).ToArray();
            int[] expected = [blocked.Id, .. tiedIds];

            Assert.Equal(expected, history.Select(counter => counter.Id).ToArray());
            Assert.Equal(new[] { 8, 5, 5 }, history.Select(counter => counter.Quantity).ToArray());
            Assert.Contains(history, counter => counter.CardId == db.BlockedCardId);
            Assert.Equal(2, history.Count(counter => counter.DrinkId == db.DrinkId));
            Assert.Equal(unrelated.Id, Assert.Single(other).Id);
            Assert.DoesNotContain(history, counter => counter.CardId == db.OtherCardId);
            Assert.Empty(missing);
            Assert.Equal(4, await CountCountersAsync(db));

            _output.WriteLine(TestReportTableBuilder.Build("Customer Drink Counter History Check",
            [
                ("Expected counter IDs", string.Join(", ", expected), "QUANTITY DESC / DRINK ASC"),
                ("Actual counter IDs", string.Join(", ", history.Select(counter => counter.Id)), "ORDER MATCHED"),
                ("Returned quantities", string.Join(", ", history.Select(counter => counter.Quantity)), "8, 5, 5 EXPECTED"),
                ("Counters for same drink", history.Count(counter => counter.DrinkId == db.DrinkId).ToString(), "2, SEPARATE CARDS"),
                ("Other customer counter", other[0].Id.ToString(), "ISOLATED OK"),
                ("Unknown customer count", missing.Count.ToString(), "EMPTY OK")
            ]));
        });
    }

    // ==========================================
    // VALIDATION (Existing result contracts)
    // ==========================================

    [Fact]
    public async Task InvalidInput_PreservesExistingResultCodes()
    {
        await WithDatabaseAsync(async db =>
        {
            OperationResult<UserDrink> card =
                await db.Repository.UpsertQuantityAsync(0, db.DrinkId, 1);
            OperationResult<UserDrink> drink =
                await db.Repository.UpsertQuantityAsync(db.CardId, -1, 1);
            OperationResult<UserDrink> zero =
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 0);
            OperationResult<UserDrink> negative =
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, -1);
            OperationResult<IReadOnlyList<UserDrink>> customer =
                await db.Repository.GetByCustomerIdAsync(0);

            AssertFailure(card, "INVALID_CARD_ID",
                string.Format(CoreResources.UserDrinkValCardIdPositive, "cardId", 0));
            AssertFailure(drink, "INVALID_DRINK_ID",
                string.Format(CoreResources.UserDrinkValDrinkIdPositive, "drinkId", -1));
            AssertFailure(zero, "INVALID_QUANTITY_DELTA",
                string.Format(CoreResources.UserDrinkQuantityDeltaPositive, "quantityDelta", 0));
            AssertFailure(negative, "INVALID_QUANTITY_DELTA",
                string.Format(CoreResources.UserDrinkQuantityDeltaPositive, "quantityDelta", -1));
            AssertFailure(customer, "INVALID_CUSTOMER_ID",
                string.Format(CoreResources.PurchaseInvalidCustomerId, 0));

            IReadOnlyList<UserDrink> empty =
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.CustomerId));
            Assert.Empty(empty);
            Assert.Equal(0, await CountCountersAsync(db));

            _output.WriteLine(TestReportTableBuilder.Build("Drink Counter Invalid Input Check",
            [
                ("Card ID 0", card.ErrorCode ?? "none", "REJECTED OK"),
                ("Drink ID -1", drink.ErrorCode ?? "none", "REJECTED OK"),
                ("Quantity delta 0", zero.ErrorCode ?? "none", "REJECTED OK"),
                ("Quantity delta -1", negative.ErrorCode ?? "none", "REJECTED OK"),
                ("Customer ID 0", customer.ErrorCode ?? "none", "REJECTED OK"),
                ("Stored counters", empty.Count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnknownForeignKey_ReturnsDatabaseFailure(bool invalidCard)
    {
        await WithDatabaseAsync(async db =>
        {
            const int unknown = 999999;

            OperationResult<UserDrink> result = await db.Repository.UpsertQuantityAsync(
                invalidCard ? unknown : db.CardId,
                invalidCard ? db.DrinkId : unknown,
                1);

            AssertFailure(result, "DB_ERROR", CoreResources.ErrorDatabaseConnection);
            int count = await CountCountersAsync(db);
            Assert.Equal(0, count);

            _output.WriteLine(TestReportTableBuilder.Build("Drink Counter Foreign Key Check",
            [
                ("Invalid reference", invalidCard ? "Card" : "Drink", "UNKNOWN ID"),
                ("Unknown ID", unknown.ToString(), "FK REJECTED"),
                ("Operation error code", result.ErrorCode ?? "none", "DB_ERROR EXPECTED"),
                ("Stored counters", count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // CHECKOUT TRANSACTIONS (Commit and rollback)
    // ==========================================

    [Fact]
    public async Task ExternalTransaction_CommitsReceiptAndCounterTogether()
    {
        await WithDatabaseAsync(async db =>
        {
            Purchase header = new(db.EmployeeId, 10.50m, cardId: db.CardId, timeStamp: TestTime);
            UserDrink pending;

            await using (var transactionContext = db.Factory.CreateDbContext())
            {
                await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
                var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
                var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

                RequireValue(await db.Purchases.AddAsync(header, transaction));
                PurchaseItem item = new(header.Id, db.DrinkId, 2, 5.25m);
                RequireValue(await db.Items.AddAsync(item, transaction));
                pending = RequireValue(
                    await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 2, transaction));

                Assert.Equal(2, pending.Quantity);
                Assert.Equal(ConnectionState.Open, connection.State);
                Assert.Same(connection, transaction.Connection);

                await efTransaction.CommitAsync();
            }

            Purchase savedHeader = RequireValue(await db.Purchases.GetByIdAsync(header.Id));
            PurchaseItem savedItem = Assert.Single(
                RequireValue(await db.Items.GetByPurchaseIdAsync(header.Id)));
            UserDrink savedCounter = Assert.Single(
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.CustomerId)));

            Assert.Equal(header.Id, savedHeader.Id);
            Assert.Equal(header.Id, savedItem.PurchaseId);
            Assert.Equal(pending.Id, savedCounter.Id);
            Assert.Equal(2, savedCounter.Quantity);
            Assert.Equal(savedItem.DrinkId, savedCounter.DrinkId);
            Assert.Equal(savedItem.Quantity, savedCounter.Quantity);

            _output.WriteLine(TestReportTableBuilder.Build("Checkout Drink Counter Commit Check",
            [
                ("Receipt ID", savedHeader.Id.ToString(), "COMMITTED OK"),
                ("Receipt item ID", savedItem.Id.ToString(), "COMMITTED OK"),
                ("Counter ID", savedCounter.Id.ToString(), "COMMITTED OK"),
                ("Purchased / counted quantity", $"{savedItem.Quantity} / {savedCounter.Quantity}", "2 / 2 MATCHED")
            ]));
        });
    }

    [Fact]
    public async Task ExternalTransaction_RollsBackNewAndIncrementedCounters()
    {
        await WithDatabaseAsync(async db =>
        {
            UserDrink existing = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 4));
            Purchase header = new(db.EmployeeId, 16.65m, cardId: db.CardId, timeStamp: TestTime);
            UserDrink incremented;
            UserDrink created;

            await using (var transactionContext = db.Factory.CreateDbContext())
            {
                await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
                var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
                var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

                RequireValue(await db.Purchases.AddAsync(header, transaction));
                OperationResult itemResult = await db.Items.AddRangeAsync(
                    [new(header.Id, db.DrinkId, 2, 5.25m), new(header.Id, db.OtherDrinkId, 1, 6.15m)],
                    transaction);
                Assert.True(itemResult.IsSuccess, itemResult.ErrorMessage);

                incremented = RequireValue(
                    await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 2, transaction));
                created = RequireValue(
                    await db.Repository.UpsertQuantityAsync(db.CardId, db.OtherDrinkId, 1, transaction));

                Assert.Equal(existing.Id, incremented.Id);
                Assert.Equal(6, incremented.Quantity);
                Assert.True(created.Id > 0);
                Assert.Equal(1, created.Quantity);
                Assert.Same(connection, transaction.Connection);

                await efTransaction.RollbackAsync();
            }

            OperationResult<Purchase> missingHeader = await db.Purchases.GetByIdAsync(header.Id);
            IReadOnlyList<PurchaseItem> missingItems =
                RequireValue(await db.Items.GetByPurchaseIdAsync(header.Id));
            UserDrink restored = Assert.Single(
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.CustomerId)));

            AssertFailure(missingHeader, "NOT_FOUND", CoreResources.PurchaseNotFound);
            Assert.Empty(missingItems);
            Assert.Equal(existing.Id, restored.Id);
            Assert.Equal(4, restored.Quantity);
            Assert.Equal(1, await CountCountersAsync(db));

            _output.WriteLine(TestReportTableBuilder.Build("Checkout Drink Counter Rollback Check",
            [
                ("Pending incremented quantity", incremented.Quantity.ToString(), "6 BEFORE ROLLBACK"),
                ("Pending new counter ID", created.Id.ToString(), "CREATED IN TRANSACTION"),
                ("Header lookup", missingHeader.ErrorCode ?? "none", "NOT_FOUND"),
                ("Remaining receipt items", missingItems.Count.ToString(), "0 EXPECTED"),
                ("Restored counter quantity", restored.Quantity.ToString(), "4 EXPECTED"),
                ("Remaining counter ID", restored.Id.ToString(), "ORIGINAL COUNTER ONLY")
            ]));
        });
    }

    [Fact]
    public async Task ExternalTransaction_ForeignKeyFailureAllowsCallerRollback()
    {
        await WithDatabaseAsync(async db =>
        {
            OperationResult<UserDrink> failed;
            UserDrink pending;

            await using (var transactionContext = db.Factory.CreateDbContext())
            {
                await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
                var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
                var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

                pending = RequireValue(
                    await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 3, transaction));

                failed = await db.Repository.UpsertQuantityAsync(db.CardId, 999999, 1, transaction);
                AssertFailure(failed, "DB_ERROR", CoreResources.ErrorDatabaseConnection);
                Assert.Same(connection, transaction.Connection);

                await efTransaction.RollbackAsync();
            }

            int count = await CountCountersAsync(db);
            Assert.Equal(0, count);

            _output.WriteLine(TestReportTableBuilder.Build("Drink Counter Failed Checkout Transaction Check",
            [
                ("Pending valid counter ID", pending.Id.ToString(), "CREATED IN TRANSACTION"),
                ("Unknown drink error", failed.ErrorCode ?? "none", "DB_ERROR"),
                ("Remaining counters", count.ToString(), "0 AFTER CALLER ROLLBACK")
            ]));
        });
    }

    [Fact]
    public async Task InvalidTransactions_AreRejectedWithoutChangingCounters()
    {
        await WithDatabaseAsync(async db =>
        {
            OperationResult<UserDrink> wrong =
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 1, new object());

            await using var transactionContext = db.Factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var completed = (SqliteTransaction)efTransaction.GetDbTransaction();
            await efTransaction.CommitAsync();

            OperationResult<UserDrink> closed =
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 1, completed);

            AssertFailure(wrong, "INVALID_TRANSACTION", CoreResources.UserDrinkExternalTransactionInvalid);
            AssertFailure(closed, "INVALID_TRANSACTION", CoreResources.UserDrinkExternalTransactionInvalid);

            int count = await CountCountersAsync(db);
            Assert.Equal(0, count);

            _output.WriteLine(TestReportTableBuilder.Build("Invalid Drink Counter Transaction Check",
            [
                ("Unsupported transaction", wrong.ErrorCode ?? "none", "REJECTED OK"),
                ("Completed transaction", closed.ErrorCode ?? "none", "REJECTED OK"),
                ("Stored counter rows", count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // SAFETY CHECKS (Cancellation and integer range)
    // ==========================================

    [Fact]
    public async Task Cancellation_PropagatesAndPreservesExistingQuantity()
    {
        await WithDatabaseAsync(async db =>
        {
            UserDrink existing = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 4));

            using CancellationTokenSource source = new();
            source.Cancel();

            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 5,
                    cancellationToken: source.Token));

            UserDrink saved = Assert.Single(
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.CustomerId)));
            Assert.Equal(existing.Id, saved.Id);
            Assert.Equal(4, saved.Quantity);

            _output.WriteLine(TestReportTableBuilder.Build("Drink Counter Cancellation Check",
            [
                ("Cancellation requested", source.IsCancellationRequested.ToString(), "TRUE EXPECTED"),
                ("Exception", cancelled.GetType().Name, "CANCELLED OK"),
                ("Original quantity", existing.Quantity.ToString(), "4 EXPECTED"),
                ("Quantity after cancellation", saved.Quantity.ToString(), "4 UNCHANGED")
            ]));
        });
    }

    [Fact]
    public async Task UpsertQuantity_RejectsOverflowWithoutChangingCounter()
    {
        await WithDatabaseAsync(async db =>
        {
            UserDrink initial = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, int.MaxValue - 1));
            UserDrink atLimit = RequireValue(
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 1));
            OperationResult<UserDrink> overflow =
                await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, 1);

            Assert.Equal(int.MaxValue - 1, initial.Quantity);
            Assert.Equal(int.MaxValue, atLimit.Quantity);
            AssertFailure(overflow, "USER_DRINK_UPSERT_ERROR", CoreResources.UserDrinkUpdateFailed);

            UserDrink stored = Assert.Single(
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.CustomerId)));
            Assert.Equal(initial.Id, stored.Id);
            Assert.Equal(int.MaxValue, stored.Quantity);

            _output.WriteLine(TestReportTableBuilder.Build("Drink Counter Integer Range Check",
            [
                ("Initial quantity", initial.Quantity.ToString(), "MAX - 1"),
                ("Quantity at limit", atLimit.Quantity.ToString(), "INT32 MAX"),
                ("Overflow attempt", overflow.ErrorCode ?? "none", "REJECTED OK"),
                ("Stored quantity", stored.Quantity.ToString(), "UNCHANGED"),
                ("Counter ID", stored.Id.ToString(), "SAME ROW")
            ]));
        });
    }

    // ==========================================
    // CONCURRENCY (Do not lose simultaneous increments)
    // ==========================================

    [Fact]
    public async Task ConcurrentUpserts_CreateOneCounterAndPreserveEveryIncrement()
    {
        await WithDatabaseAsync(async db =>
        {
            const int requestCount = 8;
            const int delta = 2;

            // Run independent calls on worker threads because SQLite's async database
            // operations may execute synchronously. Release all requests together.
            TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<OperationResult<UserDrink>>[] requests = Enumerable.Range(0, requestCount)
                .Select(_ => Task.Run(async () =>
                {
                    await start.Task;
                    return await db.Repository.UpsertQuantityAsync(db.CardId, db.DrinkId, delta);
                }))
                .ToArray();

            start.SetResult();
            OperationResult<UserDrink>[] results = await Task.WhenAll(requests);

            UserDrink[] returned = results.Select(RequireValue).ToArray();
            UserDrink saved = Assert.Single(
                RequireValue(await db.Repository.GetByCustomerIdAsync(db.CustomerId)));

            int[] quantities = returned.Select(counter => counter.Quantity).Order().ToArray();
            int[] expected = Enumerable.Range(1, requestCount).Select(index => index * delta).ToArray();

            Assert.All(returned, counter => Assert.Equal(saved.Id, counter.Id));
            Assert.Equal(expected, quantities);
            Assert.Equal(requestCount * delta, saved.Quantity);
            Assert.Equal(1, await CountCountersAsync(db));

            _output.WriteLine(TestReportTableBuilder.Build("Concurrent Drink Counter Upsert Check",
            [
                ("Concurrent requests", requestCount.ToString(), "ALL SUCCEEDED"),
                ("Increment per request", delta.ToString(), "2 EXPECTED"),
                ("Returned quantities", string.Join(", ", quantities), "ALL INCREMENTS ACCOUNTED"),
                ("Final quantity", saved.Quantity.ToString(), $"{requestCount * delta} EXPECTED"),
                ("Distinct counter IDs", returned.Select(counter => counter.Id).Distinct().Count().ToString(), "1 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // TEST HELPERS (Real migrations and isolated fixtures)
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

    private static async Task<int> CountCountersAsync(CounterTestData db)
    {
        await using var context = db.Factory.CreateDbContext();
        return await context.UserDrinks.CountAsync();
    }

    private static async Task WithDatabaseAsync(Func<CounterTestData, Task> test)
    {
        using var database = new EfTestDatabase();

        await using var context = database.Factory.CreateDbContext();
        await context.Database.MigrateAsync();

        CustomerCategory category = new("Test category");
        Employee employee = new("Test cashier", UserRole.Cashier,
            PasswordHasher.HashPassword("Test-only-password"));
        Drink drink = new("Test drink", 5.25m, "Coffee");
        Drink otherDrink = new("Other test drink", 6.15m, "Coffee");

        context.Categories.Add(category);
        context.Employees.Add(employee);
        context.Drinks.AddRange(drink, otherDrink);
        await context.SaveChangesAsync();

        Customer customer = new(category.Id, "Test customer");
        Customer other = new(category.Id, "Other customer");
        context.Customers.AddRange(customer, other);
        await context.SaveChangesAsync();

        LoyaltyCard active = new(customer.Id);
        LoyaltyCard blocked = new(customer.Id, false);
        LoyaltyCard otherCard = new(other.Id);
        context.Cards.AddRange(active, blocked, otherCard);
        await context.SaveChangesAsync();

        var data = new CounterTestData(
            database.Factory,
            new UserDrinkRepository(database.Factory),
            new PurchaseRepository(database.Factory),
            new PurchaseItemRepository(database.Factory),
            employee.Id,
            customer.Id,
            other.Id,
            active.Id,
            blocked.Id,
            otherCard.Id,
            drink.Id,
            otherDrink.Id);

        await test(data);
    }

    private sealed record CounterTestData(
        CoffeeLoyaltyDbContextFactory Factory,
        UserDrinkRepository Repository,
        PurchaseRepository Purchases,
        PurchaseItemRepository Items,
        int EmployeeId,
        int CustomerId,
        int OtherCustomerId,
        int CardId,
        int BlockedCardId,
        int OtherCardId,
        int DrinkId,
        int OtherDrinkId);
}
