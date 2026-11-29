// Overview of what is checked in this file:
// 1. Committing valid import and remapping card ownership to the new customer ID.
// 2. Rolling back imported entities when card insert fails.
// 3. Rolling back the batch on cancellation after card insert.
// 4. Rolling back an earlier drink insert when customer category foreign key is invalid.
// 5. Not reporting failure when audit logging throws after commit.
// 6. Rejecting invalid external transaction objects in DrinkRepository.
// 7. Rejecting import containing a null record before writing.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.DataTransferTransactionTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using CoffeeLoyalty.Core.Services;
using Microsoft.Data.Sqlite;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

public class DataTransferTransactionTests(ITestOutputHelper output) // Defines integration test class with console output helper
{
    private readonly ITestOutputHelper _output = output; // Stores xUnit output helper for printing tables

    [Fact] // Marks method as an xUnit fact test
    public async Task ValidImport_CommitsAllRecordsAndRemapsCardOwner() // Verifies valid import commit and card owner ID remapping
    {
        await using TestDatabase db = new(); // Creates an isolated temporary test database
        var before = db.Counts(); // Captures initial row counts before import
        await db.WritePayloadAsync(); // Writes valid import payload JSON to disk

        OperationResult<int> result = await db.CreateService().ImportFromJsonAsync(db.JsonPath); // Executes JSON import via service

        Assert.True(result.IsSuccess, result.ErrorMessage); // Asserts import succeeded
        Assert.Equal(3, result.Value); // Asserts 3 entities were imported
        Assert.Equal((before.drinks + 1, before.customers + 1, before.cards + 1), db.Counts()); // Asserts one drink, one customer, and one card were added
        Customer imported = Assert.Single(await db.Customers.GetAllAsync(), x => x.CustomerName == "Imported Customer"); // Finds the single imported customer by name
        Assert.NotEqual(99999, imported.Id); // Asserts source ID 99999 was replaced with a new ID
        Assert.Equal(15, imported.BonusBalance); // Asserts imported customer bonus balance is 15
        LoyaltyCard card = Assert.Single(await db.Cards.GetByCustomerIdAsync(imported.Id)); // Finds the single card linked to the new customer ID
        Assert.True(card.IsActive); // Asserts the imported card is active
        LogEntry log = Assert.Single(await db.Logs.GetAllAsync(), x => x.ActionType == "LogImportJson"); // Finds the single LogImportJson audit entry
        Assert.Equal(db.ManagerId, log.EmployeeId); // Asserts log attributes action to the manager
        Assert.Null(log.ObjectId); // Asserts ObjectId is null on import audit log

        _output.WriteLine(TestReportTableBuilder.Build("Valid import: all 3 records committed, customer ID remapped, card linked, and audit log written", // Prints summary table to test output
        [
            ("How many records were imported into the database", result.Value.ToString(), "3 (1 drink + 1 customer + 1 card)"), // Records imported entity count
            ("Whether old customer ID 99999 was replaced with a new ID", imported.Id.ToString(), imported.Id != 99999 ? "Remapped to new ID" : "Still 99999"), // Records remapped customer ID check
            ("Whether the imported loyalty card is active", card.IsActive.ToString(), card.IsActive ? "Card is active" : "Card is inactive"), // Records loyalty card active check
            ("Whether audit log recorded the manager employee ID", log.EmployeeId?.ToString() ?? "null", db.ManagerId == log.EmployeeId ? "Matches manager ID" : "Does not match") // Records logged manager ID check
        ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task CardInsertFailure_RollsBackDrinksCustomersAndCards() // Verifies full rollback when inserting a second card fails
    {
        await using TestDatabase db = new(); // Creates an isolated temporary test database
        var before = db.Counts(); // Captures initial row counts before import
        // Force the second card insert to fail after a drink, customer and first card have been inserted.
        db.Execute("""
            CREATE TRIGGER reject_second_import_card BEFORE INSERT ON CARDS
            WHEN NEW.isActive = 0
            BEGIN SELECT RAISE(ABORT, 'forced card failure'); END;
            """);
        DataTransferPayloadDto payload = db.Payload(); // Builds default import payload
        payload.Cards.Add(new CardTransferDto { CustomerId = 99999, IsActive = false }); // Appends second inactive card that triggers failure
        await db.WritePayloadAsync(payload); // Writes modified payload JSON to disk

        OperationResult<int> result = await db.CreateService().ImportFromJsonAsync(db.JsonPath); // Attempts import from JSON file

        Assert.False(result.IsSuccess); // Asserts import failed
        Assert.Equal("IMPORT_PERSISTENCE_ERROR", result.ErrorCode); // Asserts IMPORT_PERSISTENCE_ERROR error code
        Assert.Equal(before, db.Counts()); // Asserts row counts returned to pre-import values
        Assert.DoesNotContain(await db.Customers.GetAllAsync(), x => x.CustomerName == "Imported Customer"); // Asserts imported customer was rolled back
        Assert.DoesNotContain((await db.Drinks.GetAllAsync()).Value!, x => x.DrinkName == "Imported Drink"); // Asserts imported drink was rolled back
        Assert.Contains(await db.Logs.GetAllAsync(), x => x.ActionType == "ErrorImportJson"); // Asserts ErrorImportJson was logged

        _output.WriteLine(TestReportTableBuilder.Build("Second card insert failed: full transaction rolled back and error log recorded", // Prints summary table to test output
        [
            ("Error code returned when card insert failed", result.ErrorCode ?? "none", "IMPORT_PERSISTENCE_ERROR"), // Records returned error code
            ("Row counts (drinks, customers, cards) after rollback", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Rolled back to {before.drinks},{before.customers},{before.cards}") // Records row counts after rollback
        ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task CancellationAfterCardInsert_RollsBackEntireBatch() // Verifies batch rollback when cancelled after card insert
    {
        await using TestDatabase db = new(); // Creates an isolated temporary test database
        var before = db.Counts(); // Captures initial row counts before import
        await db.WritePayloadAsync(); // Writes valid import payload JSON to disk
        using CancellationTokenSource cancellation = new(); // Creates cancellation token source
        ICardRepository cancellingCards = new CancelAfterInsertCards(db.Cards, cancellation); // Wraps card repository to cancel after insert

        Exception ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => // Captures and asserts cancellation exception thrown during import
            db.CreateService(cancellingCards).ImportFromJsonAsync(db.JsonPath, cancellation.Token)); // Runs import with cancellation token

        Assert.Equal(before, db.Counts()); // Asserts all inserted rows were rolled back
        Assert.Contains(await db.Logs.GetAllAsync(), x => x.ActionType == "ErrorImportCancelled"); // Asserts ErrorImportCancelled was logged
        Assert.DoesNotContain(await db.Logs.GetAllAsync(), x => x.ActionType == "LogImportJson"); // Asserts LogImportJson was not logged

        _output.WriteLine(TestReportTableBuilder.Build("Import cancelled after card insert: entire batch rolled back and ErrorImportCancelled logged", // Prints summary table to test output
        [
            ("Exception type propagated on cancellation", ex.GetType().Name, "OperationCanceledException"), // Records thrown cancellation exception type
            ("Row counts (drinks, customers, cards) after rollback", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Rolled back to {before.drinks},{before.customers},{before.cards}") // Records row counts after rollback
        ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task InvalidCategoryForeignKey_RollsBackEarlierDrinkInsert() // Verifies earlier drink insert rolls back on invalid customer category ID
    {
        await using TestDatabase db = new(); // Creates an isolated temporary test database
        var before = db.Counts(); // Captures initial row counts before import
        DataTransferPayloadDto payload = db.Payload(); // Builds default import payload
        payload.Customers[0].CategoryId = 99999; // Sets non-existent category ID on imported customer
        await db.WritePayloadAsync(payload); // Writes invalid payload JSON to disk

        OperationResult<int> result = await db.CreateService().ImportFromJsonAsync(db.JsonPath); // Runs import from JSON file

        Assert.False(result.IsSuccess); // Asserts import failed
        Assert.Equal(before, db.Counts()); // Asserts earlier drink insert was rolled back

        _output.WriteLine(TestReportTableBuilder.Build("Invalid customer category ID: import rejected and earlier drink insert rolled back", // Prints summary table to test output
        [
            ("Whether import succeeded with invalid category ID", result.IsSuccess.ToString(), "False (import rejected)"), // Records failed import result
            ("Row counts (drinks, customers, cards) after rollback", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Rolled back to {before.drinks},{before.customers},{before.cards}") // Records row counts after rollback
        ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task AuditExceptionAfterCommit_DoesNotReportImportFailure() // Verifies post-commit audit exception does not fail import result
    {
        await using TestDatabase db = new(); // Creates an isolated temporary test database
        var before = db.Counts(); // Captures initial row counts before import
        await db.WritePayloadAsync(); // Writes valid import payload JSON to disk

        OperationResult<int> result = await db.CreateService(logService: new ThrowingInfoLog(db.LogService)) // Creates service with throwing info logger
            .ImportFromJsonAsync(db.JsonPath); // Imports payload from JSON file

        Assert.True(result.IsSuccess, result.ErrorMessage); // Asserts import succeeded despite audit exception
        Assert.Equal((before.drinks + 1, before.customers + 1, before.cards + 1), db.Counts()); // Asserts drink, customer, and card were committed

        _output.WriteLine(TestReportTableBuilder.Build("Audit logger threw after commit: data remains committed and import reports success", // Prints summary table to test output
        [
            ("Whether import succeeded despite post-commit log failure", result.IsSuccess.ToString(), "True (data committed)"), // Records successful import despite audit exception
            ("How many imported records were committed", result.Value.ToString(), "3 (1 drink + 1 customer + 1 card)") // Records imported record count
        ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task DrinkRepository_RejectsInvalidExternalTransaction() // Verifies DrinkRepository rejects non-SQLite transaction objects
    {
        await using TestDatabase db = new(); // Creates an isolated temporary test database
        var before = db.Counts(); // Captures initial row counts before insert attempt
        OperationResult<Drink> result = await db.Drinks.AddAsync(new Drink("New drink", 2m, "Coffee"), new object()); // Calls AddAsync with an invalid external transaction object
        Assert.False(result.IsSuccess); // Asserts insert failed
        Assert.Equal("INVALID_TRANSACTION", result.ErrorCode); // Asserts INVALID_TRANSACTION error code
        Assert.Equal(before, db.Counts()); // Asserts database rows were not modified

        _output.WriteLine(TestReportTableBuilder.Build("Non-SQLite transaction object passed to DrinkRepository: drink insert rejected", // Prints summary table to test output
        [
            ("Error code returned for external transaction object", result.ErrorCode ?? "none", "INVALID_TRANSACTION"), // Records rejected transaction error code
            ("Row counts (drinks, customers, cards) in database", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Unchanged: {before.drinks},{before.customers},{before.cards}") // Records unchanged row counts
        ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task ImportWithNullRecord_ReturnsValidationFailureWithoutWrites() // Verifies import with a null drink item fails validation without writes
    {
        await using TestDatabase db = new(); // Creates an isolated temporary test database
        var before = db.Counts(); // Captures initial row counts before import
        DataTransferPayloadDto payload = db.Payload(); // Builds default import payload
        payload.Drinks.Add(null!); // Adds a null entry to the drinks list
        await db.WritePayloadAsync(payload); // Writes modified payload JSON to disk
        OperationResult<int> result = await db.CreateService().ImportFromJsonAsync(db.JsonPath); // Runs import from JSON file
        Assert.False(result.IsSuccess); // Asserts import failed validation
        Assert.Equal("VALIDATION_FAILED", result.ErrorCode); // Asserts VALIDATION_FAILED error code
        Assert.Equal(before, db.Counts()); // Asserts no rows were written to database

        _output.WriteLine(TestReportTableBuilder.Build("Null entry in drinks list: import failed validation before any database writes", // Prints summary table to test output
        [
            ("Error code returned when drinks list contains null", result.ErrorCode ?? "none", "VALIDATION_FAILED"), // Records validation error code
            ("Row counts (drinks, customers, cards) in database", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Unchanged: {before.drinks},{before.customers},{before.cards}") // Records unchanged row counts
        ]));
    }

    // Uses real repositories and an isolated SQLite file; never touches the application database.
    private sealed class TestDatabase : IAsyncDisposable // Manages isolated temporary SQLite database and test fixtures
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"coffeeloyalty_import_{Guid.NewGuid():N}.db"); // Generates unique temporary SQLite file path
        public string JsonPath { get; } // Gets temporary JSON payload file path
        public SqliteConnectionFactory Factory { get; } // Gets SQLite connection factory
        public DrinkRepository Drinks { get; } // Gets drink repository
        public CustomerRepository Customers { get; } // Gets customer repository
        public CardRepository Cards { get; } // Gets loyalty card repository
        public LogRepository Logs { get; } // Gets log repository
        public LogService LogService { get; } // Gets audit log service
        public AuthService Auth { get; } // Gets authentication service
        public int ManagerId { get; } // Gets seeded manager employee ID
        private readonly int _categoryId; // Stores seeded Basic category ID

        public TestDatabase() // Initializes schema, seed data, session, auth, and repositories
        {
            JsonPath = Path.ChangeExtension(_path, ".json"); // Builds JSON file path matching database file path
            Factory = new(_path); // Creates SQLite connection factory for temporary database
            new DatabaseInitializer(Factory, new SeedDataFactory()).Initialize(); // Initializes database tables and seed records
            _categoryId = Scalar("SELECT categoryID FROM CATEGORIES WHERE categoryName = 'Basic';"); // Queries ID of Basic category
            ManagerId = Scalar("SELECT employeeID FROM EMPLOYEES WHERE employeeName = 'manager';"); // Queries ID of seeded manager employee
            Drinks = new(Factory); // Instantiates DrinkRepository
            Customers = new(Factory); // Instantiates CustomerRepository
            Cards = new(Factory); // Instantiates CardRepository
            Logs = new(Factory); // Instantiates LogRepository
            EmployeeSession session = new(); // Creates employee session holder
            session.SetCurrentEmployee(new Employee("manager", UserRole.Manager) { Id = ManagerId }); // Sets authenticated manager in current session
            LogService = new(Logs, session); // Instantiates LogService
            Auth = new(new EmployeeRepository(Factory), LogService, session); // Instantiates AuthService
        }

        public DataTransferService CreateService(ICardRepository? cards = null, ILogService? logService = null) => // Creates DataTransferService with optional test overrides
            new(Drinks, Customers, cards ?? Cards, new PurchaseRepository(Factory), Logs, Auth, // Passes repositories, purchases, and auth service
                logService ?? LogService, Factory); // Passes log service and SQLite connection factory

        public DataTransferPayloadDto Payload() => new() // Creates sample import payload with drink, customer, and card
        {
            Version = "1.0", // Sets payload schema version
            Drinks = [new DrinkTransferDto { DrinkName = "Imported Drink", DrinkPrice = 3m, DrinkType = "Coffee" }], // Adds sample drink DTO
            Customers = [new CustomerTransferDto { Id = 99999, CategoryId = _categoryId, CustomerName = "Imported Customer", BonusBalance = 15 }], // Adds sample customer DTO with source ID 99999
            Cards = [new CardTransferDto { CustomerId = 99999, IsActive = true }] // Adds sample card DTO referencing source customer ID 99999
        };

        public Task WritePayloadAsync(DataTransferPayloadDto? payload = null) => // Serializes and writes import payload to JsonPath
            File.WriteAllTextAsync(JsonPath, JsonSerializer.Serialize(payload ?? Payload())); // Writes JSON text asynchronously to temporary file

        public (int drinks, int customers, int cards) Counts() => // Returns row counts for drinks, customers, and cards tables
            (Scalar("SELECT COUNT(*) FROM DRINKS;"), Scalar("SELECT COUNT(*) FROM CUSTOMERS;"), Scalar("SELECT COUNT(*) FROM CARDS;")); // Queries counts across all three tables

        private int Scalar(string sql) // Executes scalar SQL query and returns integer result
        {
            using SqliteConnection connection = Factory.OpenConnection(); // Opens SQLite database connection
            using SqliteCommand command = connection.CreateCommand(); // Creates SQLite command
            command.CommandText = sql; // Assigns SQL query text
            return Convert.ToInt32(command.ExecuteScalar()); // Executes scalar query and converts to int
        }

        public void Execute(string sql) // Executes non-query SQL statement against test database
        {
            using SqliteConnection connection = Factory.OpenConnection(); // Opens SQLite database connection
            using SqliteCommand command = connection.CreateCommand(); // Creates SQLite command
            command.CommandText = sql; // Assigns SQL statement text
            command.ExecuteNonQuery(); // Executes non-query SQL statement
        }

        public ValueTask DisposeAsync() // Clears connection pool and deletes temporary test files
        {
            TestDatabasePool.Clear(_path); // Clears pooled SQLite connections for temporary DB
            if (File.Exists(JsonPath)) File.Delete(JsonPath); // Deletes temporary JSON file if it exists
            if (File.Exists(_path)) File.Delete(_path); // Deletes temporary SQLite file if it exists
            return ValueTask.CompletedTask; // Returns completed ValueTask
        }
    }

    // Cancels deterministically after a real transactional card insert, before the service commits.
    private sealed class CancelAfterInsertCards(ICardRepository inner, CancellationTokenSource source) : ICardRepository // Card repository wrapper that cancels token after card insert
    {
        public Task<IReadOnlyList<LoyaltyCard>> GetAllAsync(CancellationToken cancellationToken = default) => inner.GetAllAsync(cancellationToken); // Forwards GetAllAsync to inner repository
        public Task<LoyaltyCard?> GetByIdAsync(int cardId, CancellationToken cancellationToken = default) => inner.GetByIdAsync(cardId, cancellationToken); // Forwards GetByIdAsync to inner repository
        public Task<IReadOnlyList<LoyaltyCard>> GetByCustomerIdAsync(int customerId, CancellationToken cancellationToken = default) => inner.GetByCustomerIdAsync(customerId, cancellationToken); // Forwards GetByCustomerIdAsync to inner repository
        public Task<int> AddAsync(LoyaltyCard card, CancellationToken cancellationToken = default) => inner.AddAsync(card, cancellationToken); // Forwards AddAsync to inner repository
        public async Task<int> AddAsync(LoyaltyCard card, object? transaction, CancellationToken cancellationToken = default) // Inserts card in transaction then triggers cancellation
        {
            int id = await inner.AddAsync(card, transaction, cancellationToken); // Inserts card via inner repository
            source.Cancel(); // Triggers cancellation on CancellationTokenSource
            return id; // Returns inserted card ID
        }
        public Task<bool> SetActiveStatusAsync(int cardId, bool isActive, CancellationToken cancellationToken = default) => inner.SetActiveStatusAsync(cardId, isActive, cancellationToken); // Forwards SetActiveStatusAsync to inner repository
    }

    // Simulates an audit sink failure only on informational events after commit.
    private sealed class ThrowingInfoLog(ILogService inner) : ILogService // Audit logger wrapper that throws IOException on LogInfoAsync
    {
        public Task<OperationResult> LogInfoAsync(string objectType, string actionType, string description, // Throws IOException when writing info log after commit
            int? objectId = null, CancellationToken cancellationToken = default) => throw new IOException("Audit unavailable"); // Simulates audit sink failure
        public Task<OperationResult> LogErrorAsync(string objectType, string actionType, string description, // Forwards LogErrorAsync to inner log service
            int? objectId = null, CancellationToken cancellationToken = default) => inner.LogErrorAsync(objectType, actionType, description, objectId, cancellationToken); // Delegates error logging to inner service
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetAllAsync(CancellationToken cancellationToken = default) => inner.GetAllAsync(cancellationToken); // Forwards GetAllAsync to inner service
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByDateRangeAsync(DateTime startDate, DateTime endDate, CancellationToken cancellationToken = default) => inner.GetByDateRangeAsync(startDate, endDate, cancellationToken); // Forwards GetByDateRangeAsync to inner service
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByActionTypeAsync(string actionType, CancellationToken cancellationToken = default) => inner.GetByActionTypeAsync(actionType, cancellationToken); // Forwards GetByActionTypeAsync to inner service
    }
}