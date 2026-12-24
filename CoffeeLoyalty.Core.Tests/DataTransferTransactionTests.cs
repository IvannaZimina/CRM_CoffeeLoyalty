using CoffeeLoyalty.Infrastructure.Data;
// Overview of what is checked in this file:
// 1. Committing valid import and remapping card ownership to the new customer ID.
// 2. Rolling back imported entities when card insert fails.
// 3. Rolling back the batch on cancellation after card insert.
// 4. Rejecting invalid category references and birth dates before persistence.
// 5. Not reporting failure when audit logging throws after commit.
// 6. Rejecting invalid external transaction objects in DrinkRepository.
// 7. Rejecting import containing a null record before writing.
// 8. Linking an imported card to an existing customer.
// 9. Ignoring imported receipts and audit history while preserving existing records.
// 10. Exporting real EF Core data to the existing JSON format.
// 11. Preserving explicit card IDs, generating missing IDs and rejecting conflicts.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.DataTransferTransactionTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.Core.resources;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

public class DataTransferTransactionTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // IMPORT SUCCESS (Atomic persistence and ID remapping)
    // ==========================================

    [Fact]
    public async Task ValidImport_CommitsAllRecordsAndRemapsCardOwner()
    {
        await using TestDatabase db = new();
        var before = db.Counts();
        await db.WritePayloadAsync();

        OperationResult<int> result = await db.CreateService().ImportFromJsonAsync(db.JsonPath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(3, result.Value);
        Assert.Equal((before.drinks + 1, before.customers + 1, before.cards + 1), db.Counts());
        Customer imported = Assert.Single(await db.Customers.GetAllAsync(), x => x.CustomerName == "Imported Customer");
        Assert.NotEqual(99999, imported.Id);
        Assert.Equal(15, imported.BonusBalance);
        LoyaltyCard card = Assert.Single(await db.Cards.GetByCustomerIdAsync(imported.Id));
        Assert.True(card.Id > 0);
        Assert.True(card.IsActive);
        LogEntry log = Assert.Single(await db.Logs.GetAllAsync(), x => x.ActionType == "LogImportJson");
        Assert.Equal(db.ManagerId, log.EmployeeId);
        Assert.Null(log.ObjectId);

        _output.WriteLine(TestReportTableBuilder.Build("Valid import: all 3 records committed, customer ID remapped, card linked, and audit log written",
        [
            ("How many records were imported into the database", result.Value.ToString(), "3 (1 drink + 1 customer + 1 card)"),
            ("Whether old customer ID 99999 was replaced with a new ID", imported.Id.ToString(), imported.Id != 99999 ? "Remapped to new ID" : "Still 99999"),
            ("Whether the imported loyalty card is active", card.IsActive.ToString(), card.IsActive ? "Card is active" : "Card is inactive"),
            ("Whether audit log recorded the manager employee ID", log.EmployeeId?.ToString() ?? "null", db.ManagerId == log.EmployeeId ? "Matches manager ID" : "Does not match")
        ]));
    }

    [Fact]
    public async Task ExplicitCardId_IsPreservedWithRemappedCustomerAndBirthDate()
    {
        await using TestDatabase db = new();
        var before = db.Counts();
        int cardId = (await db.Cards.GetAllAsync()).Select(c => c.Id).DefaultIfEmpty(0).Max() + 100;
        DataTransferPayloadDto payload = db.Payload();
        payload.Cards[0].Id = cardId;
        payload.Cards[0].IsActive = false;
        payload.Customers[0].BirthDate = new DateOnly(1996, 5, 20);
        await db.WritePayloadAsync(payload);

        DataTransferService service = db.CreateService();
        var validation = await service.ValidateImportAsync(db.JsonPath);
        Assert.True(validation.IsSuccess, validation.ErrorMessage);
        var result = await service.ImportFromJsonAsync(db.JsonPath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(3, result.Value);
        Assert.Equal((before.drinks + 1, before.customers + 1, before.cards + 1), db.Counts());
        Customer imported = Assert.Single(await db.Customers.GetAllAsync(), c => c.CustomerName == "Imported Customer");
        Assert.NotEqual(99999, imported.Id);
        Assert.Equal(payload.Customers[0].BirthDate, imported.BirthDate);
        LoyaltyCard? card = await db.Cards.GetByIdAsync(cardId);
        Assert.NotNull(card);
        Assert.Equal(cardId, card.Id);
        Assert.Equal(imported.Id, card.CustomerId);
        Assert.False(card.IsActive);
        Assert.Single(await db.Cards.GetByCustomerIdAsync(imported.Id));
    }

    [Fact]
    public async Task MixedAutomaticAndExplicitIds_ReservesExplicitBeforeAuto()
    {
        await using TestDatabase db = new();
        int reserved = (await db.Cards.GetAllAsync()).Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        DataTransferPayloadDto payload = db.Payload();
        // The unnumbered record deliberately appears before the explicitly numbered one.
        payload.Cards.Add(new CardTransferDto { Id = reserved, CustomerId = 99999, IsActive = false });
        await db.WritePayloadAsync(payload);

        var result = await db.CreateService().ImportFromJsonAsync(db.JsonPath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(4, result.Value);
        Customer imported = Assert.Single(await db.Customers.GetAllAsync(), c => c.CustomerName == "Imported Customer");
        var cards = await db.Cards.GetByCustomerIdAsync(imported.Id);
        Assert.Equal(2, cards.Count);
        Assert.False(Assert.Single(cards, c => c.Id == reserved).IsActive);
        LoyaltyCard generated = Assert.Single(cards, c => c.Id != reserved);
        Assert.True(generated.Id > reserved);
        Assert.True(generated.IsActive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportCardIdConflict_IsRejectedBeforeWriting(bool conflictsWithDatabase)
    {
        await using TestDatabase db = new();
        Customer existingOwner = (await db.Customers.GetAllAsync()).First();
        int existingId = await db.Cards.AddAsync(new LoyaltyCard(existingOwner.Id));
        var before = db.Counts();
        DataTransferPayloadDto payload = db.Payload();
        int conflictingId = conflictsWithDatabase ? existingId : existingId + 100;
        payload.Cards[0].Id = conflictingId;
        if (!conflictsWithDatabase)
        {
            payload.Cards.Add(new CardTransferDto { Id = conflictingId, CustomerId = 99999 });
        }
        await db.WritePayloadAsync(payload);

        string expected = conflictsWithDatabase
            ? string.Format(CoreResources.ErrorJsonImportIdExists, "Cards", 0, "Card", conflictingId)
            : string.Format(CoreResources.ErrorJsonImportDuplicateId, "Cards", 1, conflictingId);
        await AssertRejectedAsync(db, expected);
        Assert.Equal(before, db.Counts());
        LoyaltyCard? unchanged = await db.Cards.GetByIdAsync(existingId);
        Assert.NotNull(unchanged);
        Assert.Equal(existingOwner.Id, unchanged.CustomerId);
        Assert.True(unchanged.IsActive);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    public async Task NonPositiveExplicitCardId_IsRejected(int cardId)
    {
        await using TestDatabase db = new();
        DataTransferPayloadDto payload = db.Payload();
        payload.Cards[0].Id = cardId;
        await db.WritePayloadAsync(payload);

        await AssertRejectedAsync(db, string.Format(CoreResources.ErrorJsonImportIdPositive, "Cards", 0));
    }

    // ==========================================
    // ROLLBACK (Database failure and cancellation before commit)
    // ==========================================

    [Fact]
    public async Task CardInsertFailure_RollsBackDrinksCustomersAndCards()
    {
        await using TestDatabase db = new();
        var before = db.Counts();
        // Force the second card insert to fail after a drink, customer and first card have been inserted.
        db.Execute("""
            CREATE TRIGGER reject_second_import_card BEFORE INSERT ON CARDS
            WHEN NEW.isActive = 0
            BEGIN SELECT RAISE(ABORT, 'forced card failure'); END;
            """);
        DataTransferPayloadDto payload = db.Payload();
        int explicitId = (await db.Cards.GetAllAsync()).Select(c => c.Id).DefaultIfEmpty(0).Max() + 100;
        payload.Cards[0].Id = explicitId;
        payload.Cards.Add(new CardTransferDto { CustomerId = 99999, IsActive = false });
        await db.WritePayloadAsync(payload);

        OperationResult<int> result = await db.CreateService().ImportFromJsonAsync(db.JsonPath);

        Assert.False(result.IsSuccess);
        Assert.Equal("IMPORT_PERSISTENCE_ERROR", result.ErrorCode);
        Assert.Equal(before, db.Counts());
        Assert.Null(await db.Cards.GetByIdAsync(explicitId));
        Assert.DoesNotContain(await db.Customers.GetAllAsync(), x => x.CustomerName == "Imported Customer");
        Assert.DoesNotContain((await db.Drinks.GetAllAsync()).Value!, x => x.DrinkName == "Imported Drink");
        Assert.Contains(await db.Logs.GetAllAsync(), x => x.ActionType == "ErrorImportJson");

        _output.WriteLine(TestReportTableBuilder.Build("Second card insert failed: full transaction rolled back and error log recorded",
        [
            ("Error code returned when card insert failed", result.ErrorCode ?? "none", "IMPORT_PERSISTENCE_ERROR"),
            ("Row counts (drinks, customers, cards) after rollback", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Rolled back to {before.drinks},{before.customers},{before.cards}")
        ]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAfterCardInsert_RollsBackEntireBatch(bool useExplicitId)
    {
        await using TestDatabase db = new();
        var before = db.Counts();
        DataTransferPayloadDto payload = db.Payload();
        int explicitId = (await db.Cards.GetAllAsync()).Select(c => c.Id).DefaultIfEmpty(0).Max() + 100;
        if (useExplicitId) payload.Cards[0].Id = explicitId;
        await db.WritePayloadAsync(payload);
        using CancellationTokenSource cancellation = new();
        ICardRepository cancellingCards = new CancelAfterInsertCards(db.Cards, cancellation);

        Exception ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            db.CreateService(cancellingCards).ImportFromJsonAsync(db.JsonPath, cancellation.Token));

        Assert.Equal(before, db.Counts());
        if (useExplicitId) Assert.Null(await db.Cards.GetByIdAsync(explicitId));
        Assert.Contains(await db.Logs.GetAllAsync(), x => x.ActionType == "ErrorImportCancelled" && x.Description == CoreResources.LogJsonImportCancelled);
        Assert.DoesNotContain(await db.Logs.GetAllAsync(), x => x.ActionType == "LogImportJson");

        _output.WriteLine(TestReportTableBuilder.Build("Import cancelled after card insert: entire batch rolled back and ErrorImportCancelled logged",
        [
            ("Exception type propagated on cancellation", ex.GetType().Name, "OperationCanceledException"),
            ("Row counts (drinks, customers, cards) after rollback", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Rolled back to {before.drinks},{before.customers},{before.cards}")
        ]));
    }

    [Fact]
    public async Task InvalidCategoryReference_FailsValidationBeforeWrites()
    {
        await using TestDatabase db = new();
        DataTransferPayloadDto payload = db.Payload();
        payload.Customers[0].CategoryId = 99999;
        await db.WritePayloadAsync(payload);

        await AssertRejectedAsync(db, string.Format(CoreResources.ErrorJsonImportCategoryNotFound, 0, 99999));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task MissingOrNonPositiveCategory_IsRejected(int? categoryId)
    {
        await using TestDatabase db = new();
        DataTransferPayloadDto payload = db.Payload();
        payload.Customers[0].CategoryId = categoryId;
        await db.WritePayloadAsync(payload);

        await AssertRejectedAsync(db, string.Format(CoreResources.ErrorJsonImportCategoryId, 0));
    }

    [Fact]
    public async Task FutureBirthDate_IsRejectedBeforeWrites()
    {
        await using TestDatabase db = new();
        DataTransferPayloadDto payload = db.Payload();
        payload.Customers[0].BirthDate = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
        await db.WritePayloadAsync(payload);

        await AssertRejectedAsync(db, string.Format(CoreResources.ErrorJsonImportBirthDateFuture, 0));
    }

    [Fact]
    public async Task BirthDateToday_IsAllowed()
    {
        await using TestDatabase db = new();
        DataTransferPayloadDto payload = db.Payload();
        payload.Customers[0].BirthDate = DateOnly.FromDateTime(DateTime.Today);
        await db.WritePayloadAsync(payload);

        var result = await db.CreateService().ImportFromJsonAsync(db.JsonPath);
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Customer customer = Assert.Single(await db.Customers.GetAllAsync(), c => c.CustomerName == "Imported Customer");
        Assert.Equal(payload.Customers[0].BirthDate, customer.BirthDate);
    }

    [Fact]
    public async Task MalformedBirthDate_IsRejectedWithoutWrites()
    {
        await using TestDatabase db = new();
        var before = db.Counts();
        var payload = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(db.Payload()))!;
        payload["Customers"]![0]!["BirthDate"] = "2026-02-30";
        await File.WriteAllTextAsync(db.JsonPath, payload.ToJsonString());

        DataTransferService service = db.CreateService();
        var validation = await service.ValidateImportAsync(db.JsonPath);
        Assert.False(validation.IsSuccess);
        Assert.Equal("IMPORT_READ_ERROR", validation.ErrorCode);
        var result = await service.ImportFromJsonAsync(db.JsonPath);
        Assert.False(result.IsSuccess);
        Assert.Equal("IMPORT_READ_ERROR", result.ErrorCode);
        Assert.Equal(before, db.Counts());
    }

    // Both validation and import must reject the same invalid payload.
    private static async Task AssertRejectedAsync(TestDatabase db, string expectedMessage)
    {
        var before = db.Counts();
        DataTransferService service = db.CreateService();
        var validation = await service.ValidateImportAsync(db.JsonPath);
        Assert.False(validation.IsSuccess);
        Assert.Equal("VALIDATION_FAILED", validation.ErrorCode);
        Assert.Contains(expectedMessage, validation.ErrorMessage);
        Assert.Equal(before, db.Counts());

        var import = await service.ImportFromJsonAsync(db.JsonPath);
        Assert.False(import.IsSuccess);
        Assert.Equal("VALIDATION_FAILED", import.ErrorCode);
        Assert.Contains(expectedMessage, import.ErrorMessage);
        Assert.Equal(before, db.Counts());
    }

    // ==========================================
    // AUDIT AND VALIDATION (Post-commit logging and rejected data)
    // ==========================================

    [Fact]
    public async Task AuditExceptionAfterCommit_DoesNotReportImportFailure()
    {
        await using TestDatabase db = new();
        var before = db.Counts();
        await db.WritePayloadAsync();

        OperationResult<int> result = await db.CreateService(logService: new ThrowingInfoLog(db.LogService))
            .ImportFromJsonAsync(db.JsonPath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal((before.drinks + 1, before.customers + 1, before.cards + 1), db.Counts());

        _output.WriteLine(TestReportTableBuilder.Build("Audit logger threw after commit: data remains committed and import reports success",
        [
            ("Whether import succeeded despite post-commit log failure", result.IsSuccess.ToString(), "True (data committed)"),
            ("How many imported records were committed", result.Value.ToString(), "3 (1 drink + 1 customer + 1 card)")
        ]));
    }

    [Fact]
    public async Task DrinkRepository_RejectsInvalidExternalTransaction()
    {
        await using TestDatabase db = new();
        var before = db.Counts();
        OperationResult<Drink> result = await db.Drinks.AddAsync(new Drink("New drink", 2m, "Coffee"), new object());
        Assert.False(result.IsSuccess);
        Assert.Equal("INVALID_TRANSACTION", result.ErrorCode);
        Assert.Equal(before, db.Counts());

        _output.WriteLine(TestReportTableBuilder.Build("Non-SQLite transaction object passed to DrinkRepository: drink insert rejected",
        [
            ("Error code returned for external transaction object", result.ErrorCode ?? "none", "INVALID_TRANSACTION"),
            ("Row counts (drinks, customers, cards) in database", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Unchanged: {before.drinks},{before.customers},{before.cards}")
        ]));
    }

    [Fact]
    public async Task ImportWithNullRecord_ReturnsValidationFailureWithoutWrites()
    {
        await using TestDatabase db = new();
        var before = db.Counts();
        DataTransferPayloadDto payload = db.Payload();
        payload.Drinks.Add(null!);
        await db.WritePayloadAsync(payload);
        OperationResult<int> result = await db.CreateService().ImportFromJsonAsync(db.JsonPath);
        Assert.False(result.IsSuccess);
        Assert.Equal("VALIDATION_FAILED", result.ErrorCode);
        Assert.Contains(string.Format(CoreResources.ErrorJsonImportNullRecord, "Drinks", 1), result.ErrorMessage);
        Assert.Equal(before, db.Counts());

        _output.WriteLine(TestReportTableBuilder.Build("Null entry in drinks list: import failed validation before any database writes",
        [
            ("Error code returned when drinks list contains null", result.ErrorCode ?? "none", "VALIDATION_FAILED"),
            ("Row counts (drinks, customers, cards) in database", $"{db.Counts().drinks},{db.Counts().customers},{db.Counts().cards}", $"Unchanged: {before.drinks},{before.customers},{before.cards}")
        ]));
    }

    // ==========================================
    // EXISTING DATA (Linking cards and preserving purchase and audit history)
    // ==========================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportCardForExistingCustomer_PreservesCustomerId(bool useExplicitId)
    {
        await using TestDatabase db = new();
        Customer existing = (await db.Customers.GetAllAsync()).First();
        var before = db.Counts();
        DataTransferPayloadDto payload = new()
        {
            Cards = [new CardTransferDto { CustomerId = existing.Id, IsActive = true }]
        };
        var existingCardIds = (await db.Cards.GetByCustomerIdAsync(existing.Id)).Select(c => c.Id).ToHashSet();
        int explicitId = (await db.Cards.GetAllAsync()).Select(c => c.Id).DefaultIfEmpty(0).Max() + 100;
        if (useExplicitId) payload.Cards[0].Id = explicitId;
        await db.WritePayloadAsync(payload);

        OperationResult<int> result = await db.CreateService().ImportFromJsonAsync(db.JsonPath);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(1, result.Value);
        Assert.Equal((before.drinks, before.customers, before.cards + 1), db.Counts());
        LoyaltyCard added = Assert.Single(await db.Cards.GetByCustomerIdAsync(existing.Id),
            c => !existingCardIds.Contains(c.Id));
        Assert.Equal(existing.Id, added.CustomerId);
        if (useExplicitId) Assert.Equal(explicitId, added.Id);
        Assert.True(added.IsActive);

        _output.WriteLine(TestReportTableBuilder.Build("Import Card For Existing Customer Check",
        [
            ("Imported records", result.Value.ToString(), "1 CARD OK"),
            ("Existing customer / owner ID", $"{existing.Id} / {added.CustomerId}", "MATCHED OK"),
            ("Customer rows", db.Counts().customers.ToString(), "UNCHANGED OK")
        ]));
    }

    [Fact]
    public async Task ImportWithHistory_IgnoresPayloadHistoryAndPreservesSavedRecords()
    {
        await using TestDatabase db = new();
        await using var context = db.CreateContext();
        var purchasesBefore = await context.Purchases.AsNoTracking().OrderBy(p => p.Id).Select(p => p.Id).ToListAsync();
        var itemsBefore = await context.PurchaseItems.AsNoTracking().OrderBy(p => p.Id).Select(p => p.Id).ToListAsync();
        var logsBefore = await db.Logs.GetAllAsync();
        DataTransferPayloadDto payload = db.Payload();
        payload.Purchases.Add(new PurchaseTransferDto { Id = 987654, TotalAmount = 100m });
        payload.Logs.Add(new LogTransferDto { Id = 987654, ActionType = "ImportedHistoryMarker" });
        await db.WritePayloadAsync(payload);

        var validation = await db.CreateService().ValidateImportAsync(db.JsonPath);
        Assert.True(validation.IsSuccess, validation.ErrorMessage);
        Assert.Contains(CoreResources.WarningJsonImportIgnoredHistory, validation.Value!);

        var result = await db.CreateService().ImportFromJsonAsync(db.JsonPath);
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(3, result.Value);

        var purchasesAfter = await context.Purchases.AsNoTracking().OrderBy(p => p.Id).Select(p => p.Id).ToListAsync();
        var itemsAfter = await context.PurchaseItems.AsNoTracking().OrderBy(p => p.Id).Select(p => p.Id).ToListAsync();
        var logsAfter = await db.Logs.GetAllAsync();
        Assert.Equal(purchasesBefore, purchasesAfter);
        Assert.Equal(itemsBefore, itemsAfter);
        Assert.Equal(logsBefore.Count + 1, logsAfter.Count);
        Assert.All(logsBefore, old => Assert.Contains(logsAfter,
            saved => saved.Id == old.Id && saved.Description == old.Description && saved.ActionType == old.ActionType));
        Assert.DoesNotContain(logsAfter, log => log.ActionType == "ImportedHistoryMarker");
        Assert.Single(logsAfter, log => log.ActionType == "LogImportJson");

        _output.WriteLine(TestReportTableBuilder.Build("Import Preserves Receipt And Audit History Check",
        [
            ("Imported records", result.Value.ToString(), "3 OK"),
            ("Purchase headers", $"{purchasesBefore.Count} / {purchasesAfter.Count}", "PRESERVED OK"),
            ("Receipt items", $"{itemsBefore.Count} / {itemsAfter.Count}", "PRESERVED OK"),
            ("History warning", validation.Value!.Single(), "EXPECTED OK"),
            ("New audit records", (logsAfter.Count - logsBefore.Count).ToString(), "IMPORT ONLY OK")
        ]));
    }

    // ==========================================
    // EXPORT (Real database and compatible JSON payload)
    // ==========================================

    [Fact]
    public async Task ExportFromEfDatabase_PreservesAllFiveSections()
    {
        await using TestDatabase db = new();
        await using var context = db.CreateContext();
        var counts = db.Counts();
        int purchases = await context.Purchases.CountAsync();
        int logs = await context.Logs.CountAsync();

        OperationResult<int> result = await db.CreateService().ExportToJsonAsync(db.JsonPath);
        Assert.True(result.IsSuccess, result.ErrorMessage);
        var payload = JsonSerializer.Deserialize<DataTransferPayloadDto>(await File.ReadAllTextAsync(db.JsonPath));
        Assert.NotNull(payload);
        Assert.Equal("1.0", payload.Version);
        Assert.Equal(counts.drinks, payload.Drinks.Count);
        Assert.Equal(counts.customers, payload.Customers.Count);
        Assert.Equal(counts.cards, payload.Cards.Count);
        Assert.Equal(purchases, payload.Purchases.Count);
        Assert.Equal(logs, payload.Logs.Count);
        Assert.Equal(counts.drinks + counts.customers + counts.cards + purchases + logs, result.Value);
        Assert.Equal(counts, db.Counts());
        Assert.Contains(await db.Logs.GetAllAsync(), log => log.ActionType == "LogExportJson");

        _output.WriteLine(TestReportTableBuilder.Build("EF Core Database Export Check",
        [
            ("JSON version", payload.Version, "1.0 OK"),
            ("Drinks / customers / cards", $"{payload.Drinks.Count} / {payload.Customers.Count} / {payload.Cards.Count}", "MATCHED OK"),
            ("Purchases / logs", $"{payload.Purchases.Count} / {payload.Logs.Count}", "MATCHED OK"),
            ("Total exported", result.Value.ToString(), "MATCHED OK"),
            ("Audit", "LogExportJson", "LOGGED OK")
        ]));
    }

    // ==========================================
    // TEST DATABASE (Project-local SQLite file with migrations and seed data)
    // ==========================================
    private sealed class TestDatabase : IAsyncDisposable
    {
        private readonly EfTestDatabase _database = new();
        public string JsonPath { get; }
        public CoffeeLoyaltyDbContextFactory Factory => _database.Factory;
        public DrinkRepository Drinks { get; }
        public CustomerRepository Customers { get; }
        public CardRepository Cards { get; }
        public LogRepository Logs { get; }
        public LogService LogService { get; }
        public AuthService Auth { get; }
        public int ManagerId { get; }
        private readonly int _categoryId;

        public TestDatabase()
        {
            JsonPath = Path.ChangeExtension(_database.DatabasePath, ".json");
            new DatabaseInitializer(Factory, new SeedDataFactory()).Initialize();
            using var context = Factory.CreateDbContext();
            _categoryId = context.Categories.Single(c => c.CategoryName == "Basic").Id;
            ManagerId = context.Employees.Single(e => e.EmployeeName == "manager").Id;
            Drinks = new(Factory);
            Customers = new(Factory);
            Cards = new(Factory);
            Logs = new(Factory);
            EmployeeSession session = new();
            session.SetCurrentEmployee(new Employee("manager", UserRole.Manager) { Id = ManagerId });
            LogService = new(Logs, session);
            Auth = new(new EmployeeRepository(Factory), LogService, session);
        }

        public DataTransferService CreateService(ICardRepository? cards = null, ILogService? logService = null) =>
            new(Drinks, Customers, cards ?? Cards, new PurchaseRepository(Factory), Logs, Auth,
                logService ?? LogService, new EfTransactionFactory(Factory), new CategoryRepository(Factory));

        public DataTransferPayloadDto Payload() => new()
        {
            Version = "1.0",
            Drinks = [new DrinkTransferDto { DrinkName = "Imported Drink", DrinkPrice = 3m, DrinkType = "Coffee" }],
            Customers = [new CustomerTransferDto { Id = 99999, CategoryId = _categoryId, CustomerName = "Imported Customer", BonusBalance = 15 }],
            Cards = [new CardTransferDto { CustomerId = 99999, IsActive = true }]
        };

        public Task WritePayloadAsync(DataTransferPayloadDto? payload = null) =>
            File.WriteAllTextAsync(JsonPath, JsonSerializer.Serialize(payload ?? Payload()));

        public CoffeeLoyaltyDbContext CreateContext() => Factory.CreateDbContext();

        public (int drinks, int customers, int cards) Counts()
        {
            using var context = CreateContext();
            return (context.Drinks.Count(), context.Customers.Count(), context.Cards.Count());
        }

        // Raw SQL is used only to force controlled database errors in tests.
        public void Execute(string sql)
        {
            using var context = CreateContext();
            context.Database.ExecuteSqlRaw(sql);
        }

        public ValueTask DisposeAsync()
        {
            if (File.Exists(JsonPath)) File.Delete(JsonPath);
            _database.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    // Cancels deterministically after a real transactional card insert, before the service commits.
    private sealed class CancelAfterInsertCards(ICardRepository inner, CancellationTokenSource source) : ICardRepository
    {
        public Task<IReadOnlyList<LoyaltyCard>> GetAllAsync(CancellationToken cancellationToken = default) => inner.GetAllAsync(cancellationToken);
        public Task<LoyaltyCard?> GetByIdAsync(int cardId, CancellationToken cancellationToken = default) => inner.GetByIdAsync(cardId, cancellationToken);
        public Task<IReadOnlyList<LoyaltyCard>> GetByCustomerIdAsync(int customerId, CancellationToken cancellationToken = default) => inner.GetByCustomerIdAsync(customerId, cancellationToken);
        public Task<int> AddAsync(LoyaltyCard card, CancellationToken cancellationToken = default) => inner.AddAsync(card, cancellationToken);
        public async Task<int> AddAsync(LoyaltyCard card, object? transaction, CancellationToken cancellationToken = default)
        {
            int id = await inner.AddAsync(card, transaction, cancellationToken);
            Assert.True(id > 0);
            source.Cancel();
            return id;
        }
        public async Task<int> AddWithExplicitIdAsync(LoyaltyCard card, int explicitId, object transaction, CancellationToken cancellationToken = default)
        {
            int id = await inner.AddWithExplicitIdAsync(card, explicitId, transaction, cancellationToken);
            Assert.Equal(explicitId, id);
            source.Cancel();
            return id;
        }
        public Task<bool> SetActiveStatusAsync(int cardId, bool isActive, CancellationToken cancellationToken = default) => inner.SetActiveStatusAsync(cardId, isActive, cancellationToken);
    }

    // Simulates an audit sink failure only on informational events after commit.
    private sealed class ThrowingInfoLog(ILogService inner) : ILogService
    {
        public Task<OperationResult> LogInfoAsync(string objectType, string actionType, string description,
            int? objectId = null, CancellationToken cancellationToken = default) => throw new IOException("Audit unavailable");
        public Task<OperationResult> LogErrorAsync(string objectType, string actionType, string description,
            int? objectId = null, CancellationToken cancellationToken = default) => inner.LogErrorAsync(objectType, actionType, description, objectId, cancellationToken);
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetAllAsync(CancellationToken cancellationToken = default) => inner.GetAllAsync(cancellationToken);
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByDateRangeAsync(DateTime startDate, DateTime endDate, CancellationToken cancellationToken = default) => inner.GetByDateRangeAsync(startDate, endDate, cancellationToken);
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByActionTypeAsync(string actionType, CancellationToken cancellationToken = default) => inner.GetByActionTypeAsync(actionType, cancellationToken);
    }
}
