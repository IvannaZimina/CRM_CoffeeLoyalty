// Overview of what is checked in this file:
// 1. Adding and reading drinks with generated IDs, decimal prices and nullable image paths.
// 2. Listing all drinks and filtering available drinks in ID order.
// 3. Updating drink details, clearing image paths and accepting unchanged values.
// 4. Deactivating and reactivating drinks without changing other fields.
// 5. Preserving failure codes for missing records.
// 6. Committing or rolling back drinks in an external SQLite transaction.
// 7. Rejecting invalid and completed external transactions without inserting rows.
// 8. Propagating cancellation without writing a drink.
// 9. Returning the existing database failure result when the schema is missing.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.DrinkRepositoryTests" --logger "console;verbosity=detailed"

using System.Data;
using System.Globalization;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for real EF Core drink persistence and transaction compatibility.
public class DrinkRepositoryTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // CREATE AND READ (Generated ID, price and image path)
    // ==========================================

    [Fact]
    public async Task AddAndGetDrink_ReturnsSavedValuesWithoutChangingInput()
    {
        using var database = new EfTestDatabase();
        DrinkRepository repository = await CreateRepositoryAsync(database);

        Drink input = new("Latte", 3.85m, "Coffee", true, "Assets/Images/latte.png") { Id = 999 };

        OperationResult<Drink> result = await repository.AddAsync(input);
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Drink created = Assert.IsType<Drink>(result.Value);

        Assert.NotSame(input, created);
        Assert.Equal(999, input.Id);
        Assert.True(created.Id > 0);
        Assert.NotEqual(input.Id, created.Id);

        OperationResult<Drink> read = await repository.GetByIdAsync(created.Id);
        Assert.True(read.IsSuccess, read.ErrorMessage);
        Drink saved = Assert.IsType<Drink>(read.Value);

        Assert.Equal("Latte", saved.DrinkName);
        Assert.Equal(3.85m, saved.DrinkPrice);
        Assert.Equal("Coffee", saved.DrinkType);
        Assert.True(saved.IsActive);
        Assert.Equal("Assets/Images/latte.png", saved.DrinkImageLink);

        Drink withoutImage = await AddDrinkAsync(repository, new Drink("Tea", 2m, "Tea"));
        OperationResult<Drink> readWithoutImage = await repository.GetByIdAsync(withoutImage.Id);
        Assert.True(readWithoutImage.IsSuccess, readWithoutImage.ErrorMessage);
        Drink savedWithoutImage = Assert.IsType<Drink>(readWithoutImage.Value);
        Assert.Null(savedWithoutImage.DrinkImageLink);

        _output.WriteLine(TestReportTableBuilder.Build("Drink add and read check",
        [
            ("Original input ID", input.Id.ToString(), "999 preserved"),
            ("Generated ID", created.Id.ToString(), "Positive ID assigned"),
            ("Drink name", saved.DrinkName, "Latte expected"),
            ("Drink price", Money(saved.DrinkPrice), "3.85 expected"),
            ("Drink type", saved.DrinkType, "Coffee expected"),
            ("Image path", saved.DrinkImageLink ?? "null", "Preserved"),
            ("Optional image path", savedWithoutImage.DrinkImageLink ?? "null", "null expected"),
            ("Active status", saved.IsActive.ToString(), "True expected")
        ]));
    }

    // ==========================================
    // MENU FILTERING (All drinks and available drinks)
    // ==========================================

    [Fact]
    public async Task GetAllAndAvailable_ReturnsDrinksInIdOrder()
    {
        using var database = new EfTestDatabase();
        DrinkRepository repository = await CreateRepositoryAsync(database);

        Drink first = await AddDrinkAsync(repository, new Drink("Zebra", 3.50m, "Coffee"));
        Drink inactive = await AddDrinkAsync(repository, new Drink("Mocha", 4m, "Coffee", false));
        Drink last = await AddDrinkAsync(repository, new Drink("Alpha", 2.25m, "Tea"));

        IReadOnlyList<Drink> all = await ReadListAsync(repository.GetAllAsync());
        IReadOnlyList<Drink> available = await ReadListAsync(repository.GetAvailableAsync());

        Assert.Equal(new[] { first.Id, inactive.Id, last.Id }, all.Select(drink => drink.Id));
        Assert.Equal(new[] { first.Id, last.Id }, available.Select(drink => drink.Id));
        Assert.All(available, drink => Assert.True(drink.IsActive));
        Assert.False(all[1].IsActive);

        _output.WriteLine(TestReportTableBuilder.Build("Drink availability filter check",
        [
            ("All drink IDs", Ids(all), "3 records, ID order"),
            ("Available drink IDs", Ids(available), "2 active records, ID order"),
            ("Inactive drink ID", inactive.Id.ToString(), "Excluded from available"),
            ("Inactive status stored", all[1].IsActive.ToString(), "False preserved")
        ]));
    }

    // ==========================================
    // UPDATE (Name, price, type, status and image path)
    // ==========================================

    [Fact]
    public async Task UpdateDrink_PersistsChangesAndAcceptsUnchangedValues()
    {
        using var database = new EfTestDatabase();
        DrinkRepository repository = await CreateRepositoryAsync(database);

        Drink drink = await AddDrinkAsync(repository,
            new Drink("Latte", 3.50m, "Coffee", true, "Assets/Images/latte.png"));

        drink.DrinkName = "Iced Tea";
        drink.DrinkPrice = 4.25m;
        drink.DrinkType = "Tea";
        drink.IsActive = false;
        drink.DrinkImageLink = null;

        OperationResult update = await repository.UpdateAsync(drink);
        OperationResult unchangedUpdate = await repository.UpdateAsync(drink);
        Assert.True(update.IsSuccess, update.ErrorMessage);
        Assert.True(unchangedUpdate.IsSuccess, unchangedUpdate.ErrorMessage);

        OperationResult<Drink> read = await repository.GetByIdAsync(drink.Id);
        Assert.True(read.IsSuccess, read.ErrorMessage);
        Drink saved = Assert.IsType<Drink>(read.Value);

        Assert.Equal(drink.Id, saved.Id);
        Assert.Equal("Iced Tea", saved.DrinkName);
        Assert.Equal(4.25m, saved.DrinkPrice);
        Assert.Equal("Tea", saved.DrinkType);
        Assert.False(saved.IsActive);
        Assert.Null(saved.DrinkImageLink);

        _output.WriteLine(TestReportTableBuilder.Build("Drink update check",
        [
            ("Update result", update.IsSuccess.ToString(), "True expected"),
            ("Unchanged update result", unchangedUpdate.IsSuccess.ToString(), "True expected"),
            ("Drink ID", saved.Id.ToString(), "Unchanged"),
            ("Updated name", saved.DrinkName, "Iced Tea expected"),
            ("Updated price", Money(saved.DrinkPrice), "4.25 expected"),
            ("Updated type", saved.DrinkType, "Tea expected"),
            ("Updated status", saved.IsActive.ToString(), "False expected"),
            ("Cleared image path", saved.DrinkImageLink ?? "null", "null expected")
        ]));
    }

    // ==========================================
    // ACTIVE STATUS (Deactivate and reactivate)
    // ==========================================

    [Fact]
    public async Task SetActiveStatus_PreservesOtherDrinkFields()
    {
        using var database = new EfTestDatabase();
        DrinkRepository repository = await CreateRepositoryAsync(database);

        Drink created = await AddDrinkAsync(repository,
            new Drink("Cappuccino", 3.80m, "Coffee", true, "Assets/Images/cappuccino.png"));

        OperationResult deactivate = await repository.SetActiveStatusAsync(created.Id, false);
        Assert.True(deactivate.IsSuccess, deactivate.ErrorMessage);
        IReadOnlyList<Drink> availableAfterDeactivate = await ReadListAsync(repository.GetAvailableAsync());
        Assert.Empty(availableAfterDeactivate);

        OperationResult repeatedDeactivate = await repository.SetActiveStatusAsync(created.Id, false);
        Assert.True(repeatedDeactivate.IsSuccess, repeatedDeactivate.ErrorMessage);

        OperationResult reactivate = await repository.SetActiveStatusAsync(created.Id, true);
        Assert.True(reactivate.IsSuccess, reactivate.ErrorMessage);

        IReadOnlyList<Drink> availableAfterReactivate = await ReadListAsync(repository.GetAvailableAsync());
        Drink saved = Assert.Single(availableAfterReactivate);
        Assert.Equal(created.Id, saved.Id);
        Assert.True(saved.IsActive);
        Assert.Equal(created.DrinkName, saved.DrinkName);
        Assert.Equal(created.DrinkPrice, saved.DrinkPrice);
        Assert.Equal(created.DrinkType, saved.DrinkType);
        Assert.Equal(created.DrinkImageLink, saved.DrinkImageLink);

        _output.WriteLine(TestReportTableBuilder.Build("Drink activation and deactivation check",
        [
            ("Available after deactivation", availableAfterDeactivate.Count.ToString(), "0 expected"),
            ("Repeat deactivation result", repeatedDeactivate.IsSuccess.ToString(), "True expected"),
            ("Available after reactivation", availableAfterReactivate.Count.ToString(), "1 expected"),
            ("Price after status changes", Money(saved.DrinkPrice), "3.80 preserved"),
            ("Image after status changes", saved.DrinkImageLink ?? "null", "Preserved")
        ]));
    }

    // ==========================================
    // MISSING RECORDS (Existing operation failure codes)
    // ==========================================

    [Fact]
    public async Task MissingDrink_ReturnsOriginalFailureCodes()
    {
        using var database = new EfTestDatabase();
        DrinkRepository repository = await CreateRepositoryAsync(database);

        OperationResult<Drink> read = await repository.GetByIdAsync(999);
        OperationResult update = await repository.UpdateAsync(new Drink("Missing", 2m, "Tea") { Id = 999 });
        OperationResult status = await repository.SetActiveStatusAsync(999, false);

        Assert.True(read.IsFailure);
        Assert.Null(read.Value);
        Assert.Equal("GetByIdAsync", read.ErrorCode);
        Assert.True(update.IsFailure);
        Assert.Equal("UpdateAsync", update.ErrorCode);
        Assert.True(status.IsFailure);
        Assert.Equal("SetActiveStatusAsync", status.ErrorCode);

        _output.WriteLine(TestReportTableBuilder.Build("Missing drink check",
        [
            ("GetByIdAsync error", read.ErrorCode ?? "none", "GetByIdAsync expected"),
            ("UpdateAsync error", update.ErrorCode ?? "none", "UpdateAsync expected"),
            ("SetActiveStatusAsync error", status.ErrorCode ?? "none", "SetActiveStatusAsync expected")
        ]));
    }

    // ==========================================
    // EXTERNAL TRANSACTIONS (Caller controls commit and rollback)
    // ==========================================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddDrink_ExternalTransaction_RemainsOwnedByCaller(bool commit)
    {
        using var database = new EfTestDatabase();
        DrinkRepository repository = await CreateRepositoryAsync(database);

        await using var transactionContext = database.Factory.CreateDbContext();
        await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
        var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
        var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

        OperationResult<Drink> firstResult = await repository.AddAsync(
            new Drink("Imported Latte", 3.75m, "Coffee"), transaction);
        OperationResult<Drink> secondResult = await repository.AddAsync(
            new Drink("Imported Tea", 2.50m, "Tea", false), transaction);

        Assert.True(firstResult.IsSuccess, firstResult.ErrorMessage);
        Assert.True(secondResult.IsSuccess, secondResult.ErrorMessage);
        Drink first = Assert.IsType<Drink>(firstResult.Value);
        Drink second = Assert.IsType<Drink>(secondResult.Value);
        Assert.True(first.Id > 0);
        Assert.True(second.Id > first.Id);

        // Both contexts have been disposed, but the caller's transaction must still be active.
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Same(connection, transaction.Connection);

        // Read pending rows through the context that owns the transaction.
        int uncommittedRows = await transactionContext.Drinks.CountAsync();
        Assert.Equal(2, uncommittedRows);

        if (commit)
        {
            await efTransaction.CommitAsync();
        }
        else
        {
            await efTransaction.RollbackAsync();
        }

        IReadOnlyList<Drink> all = await ReadListAsync(repository.GetAllAsync());
        int expectedCount = commit ? 2 : 0;
        Assert.Equal(expectedCount, all.Count);

        _output.WriteLine(TestReportTableBuilder.Build("External transaction ownership check",
        [
            ("Generated IDs", $"{first.Id}, {second.Id}", "Positive IDs"),
            ("Rows in caller transaction", uncommittedRows.ToString(), "2 expected"),
            ("Caller action", commit ? "Commit" : "Rollback", "Caller owns transaction"),
            ("Rows after caller action", all.Count.ToString(), $"{expectedCount} expected")
        ]));
    }

    // ==========================================
    // INVALID TRANSACTIONS (No changes to the database)
    // ==========================================

    [Fact]
    public async Task AddDrink_InvalidOrCompletedTransaction_IsRejected()
    {
        using var database = new EfTestDatabase();
        DrinkRepository repository = await CreateRepositoryAsync(database);

        OperationResult<Drink> invalid = await repository.AddAsync(
            new Drink("Invalid", 2m, "Tea"), new object());

        await using var transactionContext = database.Factory.CreateDbContext();
        await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
        var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
        await efTransaction.RollbackAsync();

        OperationResult<Drink> completed = await repository.AddAsync(
            new Drink("Completed", 2m, "Tea"), transaction);

        Assert.True(invalid.IsFailure);
        Assert.Equal("INVALID_TRANSACTION", invalid.ErrorCode);
        Assert.True(completed.IsFailure);
        Assert.Equal("INVALID_TRANSACTION", completed.ErrorCode);

        IReadOnlyList<Drink> all = await ReadListAsync(repository.GetAllAsync());
        Assert.Empty(all);

        _output.WriteLine(TestReportTableBuilder.Build("Invalid transaction check",
        [
            ("Invalid object error", invalid.ErrorCode ?? "none", "INVALID_TRANSACTION"),
            ("Completed transaction error", completed.ErrorCode ?? "none", "INVALID_TRANSACTION"),
            ("Rows stored", all.Count.ToString(), "0 expected")
        ]));
    }

    // ==========================================
    // CANCELLATION (No insert for a cancelled operation)
    // ==========================================

    [Fact]
    public async Task AddDrink_Cancelled_ReturnsNoRow()
    {
        using var database = new EfTestDatabase();
        DrinkRepository repository = await CreateRepositoryAsync(database);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.AddAsync(new Drink("Cancelled", 2m, "Tea"), cancellation.Token));

        IReadOnlyList<Drink> all = await ReadListAsync(repository.GetAllAsync());
        Assert.Empty(all);

        _output.WriteLine(TestReportTableBuilder.Build("Drink cancellation check",
        [
            ("Cancellation exception", error.GetType().Name, "Propagated"),
            ("Rows after cancellation", all.Count.ToString(), "0 expected")
        ]));
    }

    // ==========================================
    // DATABASE FAILURE (Existing OperationResult error contract)
    // ==========================================

    [Fact]
    public async Task GetAll_WhenSchemaIsMissing_ReturnsDatabaseFailure()
    {
        using var database = new EfTestDatabase();

        // Deliberately do not apply migrations in this test.
        DrinkRepository repository = new(database.Factory);
        OperationResult<IReadOnlyList<Drink>> result = await repository.GetAllAsync();

        Assert.True(result.IsFailure);
        Assert.Null(result.Value);
        Assert.Equal(nameof(CoreResources.ErrorDatabaseConnection), result.ErrorCode);
        Assert.Equal(CoreResources.ErrorDatabaseConnection, result.ErrorMessage);

        _output.WriteLine(TestReportTableBuilder.Build("Drink database failure check",
        [
            ("Operation succeeded", result.IsSuccess.ToString(), "False expected"),
            ("Error code", result.ErrorCode ?? "none", "ErrorDatabaseConnection"),
            ("Returned value", result.Value is null ? "null" : "not null", "null expected")
        ]));
    }

    // ==========================================
    // TEST HELPERS (EF migrations and reusable assertions)
    // ==========================================

    private static async Task<DrinkRepository> CreateRepositoryAsync(EfTestDatabase database)
    {
        await using var context = database.Factory.CreateDbContext();
        await context.Database.MigrateAsync();
        return new DrinkRepository(database.Factory);
    }

    private static async Task<Drink> AddDrinkAsync(DrinkRepository repository, Drink drink)
    {
        OperationResult<Drink> result = await repository.AddAsync(drink);
        Assert.True(result.IsSuccess, result.ErrorMessage);
        return Assert.IsType<Drink>(result.Value);
    }

    private static async Task<IReadOnlyList<Drink>> ReadListAsync(
        Task<OperationResult<IReadOnlyList<Drink>>> operation)
    {
        OperationResult<IReadOnlyList<Drink>> result = await operation;
        Assert.True(result.IsSuccess, result.ErrorMessage);
        return Assert.IsAssignableFrom<IReadOnlyList<Drink>>(result.Value);
    }

    private static string Ids(IEnumerable<Drink> drinks) =>
        string.Join(", ", drinks.Select(drink => drink.Id));

    private static string Money(decimal value) =>
        value.ToString("0.00", CultureInfo.InvariantCulture);
}
