using CoffeeLoyalty.Infrastructure.Data;
// Overview of what is checked in this file:
// 1. Denying unauthenticated export, validation, and import.
// 2. Denying export for non-Manager roles.
// 3. Exporting all sections to JSON as Manager.
// 4. Validating payload with ignored history and returning warnings.
// 5. Rejecting invalid import data (duplicate drink, negative price, unknown customer).
// 6. Importing valid data and remapping customer IDs to cards.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.DataTransferServiceAccessTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.Core.resources;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Unit tests for DataTransferService (with fake repositories): Manager-only access,
// JSON export, import validation, and import execution.
public class DataTransferServiceAccessTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // ACCESS CONTROL (Manager-only operations)
    // ==========================================

    // Calls export, validation, and import without authentication.
    // All three fail with ACCESS_DENIED and log ErrorAccessDenied; no file is created and no repository is called.
    [Fact]
    public async Task Methods_WhenUnauthenticated_DenyAccessAndLogError()
    {
        // Set up unauthenticated auth service and fake dependencies.
        FakeAuthService authService = new()
        {
            IsAuthenticated = false,
            CurrentRole = null,
            CurrentEmployee = null
        };

        FakeLogService logService = new();
        FakeDrinkRepository drinkRepo = new();
        FakeCustomerRepository customerRepo = new();
        FakeCardRepository cardRepo = new();
        FakePurchaseRepository purchaseRepo = new();
        FakeLogRepository logRepo = new();

        using EfTestDatabase database = new();
        DataTransferService service = new(
            drinkRepo, customerRepo, cardRepo, purchaseRepo, logRepo,
            authService, logService, new EfTransactionFactory(database.Factory), new FakeCategoryRepository());

        string tempFile = Path.ChangeExtension(database.DatabasePath, ".json");

        try
        {
            // Invoke export, validation, and import while logged out.
            OperationResult<int> exportResult = await service.ExportToJsonAsync(tempFile);
            OperationResult<IReadOnlyList<string>> validateResult = await service.ValidateImportAsync(tempFile);
            OperationResult<int> importResult = await service.ImportFromJsonAsync(tempFile);

            // Check ACCESS_DENIED errors, error logs, missing file, and untouched repositories.
            Assert.False(exportResult.IsSuccess);
            Assert.Equal("ACCESS_DENIED", exportResult.ErrorCode);
            Assert.Equal(CoreResources.ErrorJsonTransferAccessDenied, exportResult.ErrorMessage);

            Assert.False(validateResult.IsSuccess);
            Assert.Equal("ACCESS_DENIED", validateResult.ErrorCode);

            Assert.False(importResult.IsSuccess);
            Assert.Equal("ACCESS_DENIED", importResult.ErrorCode);

            Assert.Equal(3, logService.ErrorEntries.Count);
            Assert.All(logService.ErrorEntries, entry => Assert.Equal("ErrorAccessDenied", entry.ActionType));
            Assert.False(File.Exists(tempFile));
            Assert.False(drinkRepo.GetAllCalled);
            Assert.False(customerRepo.GetAllCalled);
            Assert.False(cardRepo.GetAllCalled);
            Assert.False(purchaseRepo.GetAllCalled);
            Assert.False(logRepo.GetAllCalled);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Unauthenticated user: export, validation, and import are blocked and ErrorAccessDenied is logged",
            [
                ("Whether user is authenticated", authService.IsAuthenticated.ToString(), "False (logged out)"),
                ("Result code when calling ExportToJsonAsync", exportResult.ErrorCode ?? "none", "ACCESS_DENIED"),
                ("Result code when calling ValidateImportAsync", validateResult.ErrorCode ?? "none", "ACCESS_DENIED"),
                ("Result code when calling ImportFromJsonAsync", importResult.ErrorCode ?? "none", "ACCESS_DENIED"),
                ("How many ErrorAccessDenied entries were logged", logService.ErrorEntries.Count.ToString(), "3 (one per blocked call)"),
                ("Whether any repository was queried", (drinkRepo.GetAllCalled || customerRepo.GetAllCalled || cardRepo.GetAllCalled || purchaseRepo.GetAllCalled || logRepo.GetAllCalled).ToString(), "False (no data read)")
            ]));
        }
        finally
        {
            // Delete temporary file if present.
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    // Calls export as an authenticated Cashier (not a Manager).
    // Access is denied with ACCESS_DENIED, ErrorAccessDenied is logged, and drink repository is not called.
    [Fact]
    public async Task Methods_WhenRoleIsNotManager_DenyAccessAndLogError()
    {
        // Set up authenticated Cashier session.
        FakeAuthService authService = new()
        {
            IsAuthenticated = true,
            CurrentRole = UserRole.Cashier,
            CurrentEmployee = null
        };

        FakeLogService logService = new();
        FakeDrinkRepository drinkRepo = new();

        using EfTestDatabase database = new();
        DataTransferService service = new(
            drinkRepo, new FakeCustomerRepository(), new FakeCardRepository(),
            new FakePurchaseRepository(), new FakeLogRepository(),
            authService, logService, new EfTransactionFactory(database.Factory), new FakeCategoryRepository());

        string dummyPath = Path.ChangeExtension(database.DatabasePath, ".json");

        // Attempt export as Cashier.
        OperationResult<int> exportResult = await service.ExportToJsonAsync(dummyPath);

        // Check denial, error log entry, and that GetAllAsync was not called.
        Assert.False(exportResult.IsSuccess);
        Assert.Equal("ACCESS_DENIED", exportResult.ErrorCode);
        Assert.Single(logService.ErrorEntries);
        Assert.Equal("ErrorAccessDenied", logService.ErrorEntries[0].ActionType);
        Assert.False(drinkRepo.GetAllCalled);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Cashier role attempting export: access denied, ErrorAccessDenied logged, drinks not read",
        [
            ("Current user role attempting export", authService.CurrentRole?.ToString() ?? "none", "Cashier (Manager required)"),
            ("Result code when Cashier calls ExportToJsonAsync", exportResult.ErrorCode ?? "none", "ACCESS_DENIED"),
            ("Audit log recorded for denied export", logService.ErrorEntries[0].ActionType, "ErrorAccessDenied"),
            ("Whether DrinkRepository.GetAllAsync was called", drinkRepo.GetAllCalled.ToString(), "False (blocked early)")
        ]));
    }

    // ==========================================
    // EXPORT (JSON sections and audit)
    // ==========================================

    // Exports sample data (1 drink, 1 customer, 1 card, 1 purchase, 1 log) to JSON as Manager and reads it back.
    // Result equals total record count (5); file has all 5 sections with expected values;
    // log EmployeeId and ObjectId are preserved; LogExportJson is recorded.
    [Fact]
    public async Task ExportToJsonAsync_WhenManagerAuthenticated_ExportsAllSectionsAndLogsInfo()
    {
        // Authenticate as Manager and seed sample records across all 5 repositories.
        FakeAuthService authService = new()
        {
            IsAuthenticated = true,
            CurrentRole = UserRole.Manager,
            CurrentEmployee = null
        };

        FakeLogService logService = new();

        Drink drink1 = new(
            drinkName: "Latte", drinkPrice: 3.50m, drinkType: "Coffee",
            isActive: true, drinkImageLink: null)
        { Id = 1 };

        Customer customer1 = new(
            categoryId: 1, customerName: "Anna", bonusBalance: 25, birthDate: null, isActive: true,
            timeStamp: new DateTime(2026, 1, 10, 10, 0, 0, DateTimeKind.Utc))
        { Id = 10 };

        LoyaltyCard card1 = new(customerId: 10, isActive: true) { Id = 100 };

        Purchase purchase1 = new(
            cardId: 100, employeeId: 1, totalAmount: 3.50m, bonusesSpent: 0, bonusesEarned: 1,
            timeStamp: new DateTime(2026, 1, 10, 10, 5, 0, DateTimeKind.Utc))
        { Id = 200 };

        LogEntry logEntry1 = new(
            objectId: 15, objectType: "Auth", actionType: "LogLogin",
            description: "Manager signed in.",
            timeStamp: new DateTime(2026, 1, 10, 9, 55, 0, DateTimeKind.Utc),
            employeeId: 2)
        { Id = 300 };

        using EfTestDatabase database = new();
        DataTransferService service = new(
            new FakeDrinkRepository([drink1]),
            new FakeCustomerRepository([customer1]),
            new FakeCardRepository([card1]),
            new FakePurchaseRepository([purchase1]),
            new FakeLogRepository([logEntry1]),
            authService, logService, new EfTransactionFactory(database.Factory), new FakeCategoryRepository());

        string tempFile = Path.ChangeExtension(database.DatabasePath, ".json");

        try
        {
            // Export data to JSON and deserialize it back for inspection.
            OperationResult<int> result = await service.ExportToJsonAsync(tempFile);

            Assert.True(result.IsSuccess);
            Assert.Equal(5, result.Value);
            Assert.True(File.Exists(tempFile));

            string json = await File.ReadAllTextAsync(tempFile);
            DataTransferPayloadDto? payload = JsonSerializer.Deserialize<DataTransferPayloadDto>(
                json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            // Check all 5 exported sections, log IDs, JSON text, and LogExportJson entry.
            Assert.NotNull(payload);
            Assert.Single(payload!.Drinks);
            Assert.Equal("Latte", payload.Drinks[0].DrinkName);
            Assert.Single(payload.Customers);
            Assert.Equal("Anna", payload.Customers[0].CustomerName);
            Assert.Single(payload.Cards);
            Assert.Equal(10, payload.Cards[0].CustomerId);
            Assert.Single(payload.Purchases);
            Assert.Equal(3.50m, payload.Purchases[0].TotalAmount);
            Assert.Single(payload.Logs);
            Assert.Equal("LogLogin", payload.Logs[0].ActionType);
            Assert.Equal(2, payload.Logs[0].EmployeeId);
            Assert.Equal(15, payload.Logs[0].ObjectId);
            Assert.Contains("\"EmployeeId\": 2", json);

            Assert.Single(logService.InfoEntries);
            Assert.Equal("LogExportJson", logService.InfoEntries[0].ActionType);

            // Print exported dataset summary table.
            _output.WriteLine(TestReportTableBuilder.Build("Manager export to JSON: all 5 sections exported with expected data and LogExportJson written",
            [
                ("Exported drinks section content", $"{payload.Drinks.Count}: {payload.Drinks[0].DrinkName} ({payload.Drinks[0].DrinkPrice})", "1 drink (Latte, 3.50)"),
                ("Exported customers section content", $"{payload.Customers.Count}: {payload.Customers[0].CustomerName} (bonus {payload.Customers[0].BonusBalance})", "1 customer (Anna, bonus 25)"),
                ("Exported cards section content", $"{payload.Cards.Count}: customerId={payload.Cards[0].CustomerId}", "1 card (customerId=10)"),
                ("Exported purchases section content", $"{payload.Purchases.Count}: total={payload.Purchases[0].TotalAmount}", "1 purchase (total=3.50)"),
                ("Exported logs section & IDs preserved", $"{payload.Logs[0].ActionType} (emp={payload.Logs[0].EmployeeId}, obj={payload.Logs[0].ObjectId})", "LogLogin (emp=2, obj=15)"),
                ("Total records reported by export", result.Value.ToString(), "5 (1 per section)"),
                ("Info log written after export", logService.InfoEntries[0].ActionType, "LogExportJson")
            ]));
        }
        finally
        {
            // Delete temporary export file.
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    // Validates a valid import file containing Purchases and Logs (legacy format without EmployeeId).
    // Validation succeeds and returns a warning that purchases and logs are ignored on import;
    // no validation errors are logged.
    [Fact]
    public async Task ValidateImportAsync_WhenValidPayloadWithIgnoredHistory_ReturnsSuccessWithWarning()
    {
        // Authenticate as Manager and build payload with Purchases and Logs.
        FakeAuthService authService = new()
        {
            IsAuthenticated = true,
            CurrentRole = UserRole.Manager,
            CurrentEmployee = null
        };

        FakeLogService logService = new();

        using EfTestDatabase database = new();
        DataTransferService service = new(
            new FakeDrinkRepository(), new FakeCustomerRepository(), new FakeCardRepository(),
            new FakePurchaseRepository(), new FakeLogRepository(),
            authService, logService, new EfTransactionFactory(database.Factory), new FakeCategoryRepository());

        DataTransferPayloadDto payload = new()
        {
            Version = "1.0",
            Drinks =
            [
                new DrinkTransferDto { DrinkName = "Cappuccino", DrinkPrice = 4.00m, DrinkType = "Coffee", IsActive = true }
            ],
            Customers =
            [
                new CustomerTransferDto { Id = 50, CategoryId = 1, CustomerName = "Mark", BonusBalance = 10, IsActive = true }
            ],
            Cards =
            [
                new CardTransferDto { CustomerId = 50, IsActive = true }
            ],
            Purchases =
            [
                new PurchaseTransferDto { Id = 1, TotalAmount = 4.00m }
            ],
            Logs =
            [
                new LogTransferDto { Id = 1, ActionType = "LogPurchase" }
            ]
        };

        string tempFile = Path.ChangeExtension(database.DatabasePath, ".json");
        JsonNode legacyPayload = JsonSerializer.SerializeToNode(payload)!;
        legacyPayload["Logs"]![0]!.AsObject().Remove("EmployeeId");
        await File.WriteAllTextAsync(tempFile, legacyPayload.ToJsonString());

        try
        {
            // Validate payload from temporary JSON file.
            OperationResult<IReadOnlyList<string>> result = await service.ValidateImportAsync(tempFile);

            // Check success, non-empty warnings, and zero validation errors logged.
            Assert.True(result.IsSuccess);
            Assert.NotNull(result.Value);
            Assert.NotEmpty(result.Value!);
            Assert.Contains(CoreResources.WarningJsonImportIgnoredHistory, result.Value!);
            Assert.Empty(logService.ErrorEntries);

            // Print validation result table.
            _output.WriteLine(TestReportTableBuilder.Build("Valid legacy payload with history: validation passes, warns about ignored history, and logs no errors",
            [
                ("Drink item validated", $"{payload.Drinks[0].DrinkName} ({payload.Drinks[0].DrinkPrice})", "Cappuccino (4.00)"),
                ("Customer item validated", $"{payload.Customers[0].CustomerName} (id={payload.Customers[0].Id})", "Mark (id=50)"),
                ("Card item validated", $"customerId={payload.Cards[0].CustomerId}", "customerId=50"),
                ("Number of warnings returned for ignored history", result.Value!.Count.ToString(), ">= 1 warning returned"),
                ("Number of validation errors logged", logService.ErrorEntries.Count.ToString(), "0 (no validation errors)")
            ]));
        }
        finally
        {
            // Delete temporary validation file.
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    // ==========================================
    // VALIDATION (Invalid data and structured responses)
    // ==========================================

    // Validates an import file with a duplicate drink name, negative price, and a card for a missing customer.
    // Validation is rejected with VALIDATION_FAILED and ErrorImportValidation is logged.
    [Fact]
    public async Task ValidateImportAsync_WhenInvalidData_ReturnsFailureAndLogsError()
    {
        // Seed existing drink "Espresso" and prepare invalid import items.
        FakeAuthService authService = new()
        {
            IsAuthenticated = true,
            CurrentRole = UserRole.Manager,
            CurrentEmployee = null
        };

        FakeLogService logService = new();
        Drink existingDrink = new("Espresso", 2.50m, "Coffee", true, null) { Id = 1 };

        using EfTestDatabase database = new();
        DataTransferService service = new(
            new FakeDrinkRepository([existingDrink]), new FakeCustomerRepository(), new FakeCardRepository(),
            new FakePurchaseRepository(), new FakeLogRepository(),
            authService, logService, new EfTransactionFactory(database.Factory), new FakeCategoryRepository());

        DataTransferPayloadDto invalidPayload = new()
        {
            Version = "1.0",
            Drinks =
            [
                new DrinkTransferDto { DrinkName = "Espresso", DrinkPrice = -1m, DrinkType = "Coffee" }
            ],
            Customers = [],
            Cards =
            [
                new CardTransferDto { CustomerId = 999, IsActive = true }
            ]
        };

        string tempFile = Path.ChangeExtension(database.DatabasePath, ".json");
        await File.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(invalidPayload));

        try
        {
            // Validate invalid payload.
            OperationResult<IReadOnlyList<string>> result = await service.ValidateImportAsync(tempFile);

            // Check VALIDATION_FAILED code and ErrorImportValidation log entry.
            Assert.False(result.IsSuccess);
            Assert.Equal("VALIDATION_FAILED", result.ErrorCode);
            Assert.Single(logService.ErrorEntries);
            Assert.Equal("ErrorImportValidation", logService.ErrorEntries[0].ActionType);

            // Print rejected items table.
            _output.WriteLine(TestReportTableBuilder.Build("Invalid import data (duplicate drink, negative price, unknown card owner): rejected with VALIDATION_FAILED",
            [
                ("Duplicate drink name checked", invalidPayload.Drinks[0].DrinkName ?? "(null)", "Espresso already exists"),
                ("Negative drink price checked", invalidPayload.Drinks[0].DrinkPrice?.ToString() ?? "(null)", "-1 (< 0 invalid)"),
                ("Card referencing unknown customer checked", $"customerId={invalidPayload.Cards[0].CustomerId}", "customerId=999 not found"),
                ("Error code returned by validation", result.ErrorCode ?? "none", "VALIDATION_FAILED"),
                ("Error log recorded for failed validation", logService.ErrorEntries[0].ActionType, "ErrorImportValidation")
            ]));
        }
        finally
        {
            // Delete temporary validation file.
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    // ==========================================
    // IMPORT (ID remapping and persistence)
    // ==========================================

    // Imports a valid payload (drink, customer with source ID 77, and card for that customer) as Manager.
    // 3 records are imported; card is linked to the NEW database customer ID (500), not source ID 77;
    // LogImportJson is recorded.
    [Fact]
    public async Task ImportFromJsonAsync_WhenValidPayload_ImportsEntitiesAndMapsCustomerIds()
    {
        // Authenticate as Manager and configure customer repository to assign ID 500.
        FakeAuthService authService = new()
        {
            IsAuthenticated = true,
            CurrentRole = UserRole.Manager,
            CurrentEmployee = null
        };

        FakeLogService logService = new();
        FakeDrinkRepository drinkRepo = new();
        FakeCustomerRepository customerRepo = new([], nextId: 500);
        FakeCardRepository cardRepo = new();

        using EfTestDatabase database = new();
        DataTransferService service = new(
            drinkRepo, customerRepo, cardRepo, new FakePurchaseRepository(), new FakeLogRepository(),
            authService, logService, new EfTransactionFactory(database.Factory), new FakeCategoryRepository());

        DataTransferPayloadDto payload = new()
        {
            Version = "1.0",
            Drinks =
            [
                new DrinkTransferDto { DrinkName = "Americano", DrinkPrice = 3.00m, DrinkType = "Coffee", IsActive = true }
            ],
            Customers =
            [
                new CustomerTransferDto { Id = 77, CategoryId = 1, CustomerName = "Elena", BonusBalance = 15, IsActive = true }
            ],
            Cards =
            [
                new CardTransferDto { CustomerId = 77, IsActive = true }
            ]
        };

        string tempFile = Path.ChangeExtension(database.DatabasePath, ".json");
        await File.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(payload));

        try
        {
            // Run import from JSON file.
            OperationResult<int> result = await service.ImportFromJsonAsync(tempFile);

            // Check total imported count (3), added entities, remapped card CustomerId (500), and LogImportJson.
            Assert.True(result.IsSuccess);
            Assert.Equal(3, result.Value);
            Assert.Single(drinkRepo.AddedDrinks);
            Assert.Single(customerRepo.AddedCustomers);
            Assert.Single(cardRepo.AddedCards);
            Assert.Equal(500, cardRepo.AddedCards[0].CustomerId);
            Assert.Single(logService.InfoEntries);
            Assert.Equal("LogImportJson", logService.InfoEntries[0].ActionType);

            // Print imported items and ID mapping table.
            _output.WriteLine(TestReportTableBuilder.Build("Valid import execution: 3 records added, customer ID remapped from 77 to 500, card linked to 500",
            [
                ("Drink added to repository", $"{drinkRepo.AddedDrinks[0].DrinkName} ({drinkRepo.AddedDrinks[0].DrinkPrice})", "Americano (3.00)"),
                ("Customer added & ID remapped from 77", $"{customerRepo.AddedCustomers[0].CustomerName}: 77 -> {customerRepo.AddedCustomers[0].Id}", "Elena: 77 -> 500"),
                ("Card linked to remapped customer ID", $"customerId={cardRepo.AddedCards[0].CustomerId}", "customerId=500 (not 77)"),
                ("Total records reported as imported", result.Value.ToString(), "3 (1 drink + 1 customer + 1 card)"),
                ("Info log written after import", logService.InfoEntries[0].ActionType, "LogImportJson")
            ]));
        }
        finally
        {
            // Delete temporary import file.
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    // ==========================================
    // TEST DOUBLES (Isolated service dependencies)
    // ==========================================

    // Fake IAuthService with manually configured authentication and role state.
    private sealed class FakeAuthService : IAuthService
    {
        public bool IsAuthenticated { get; set; }
        public UserRole? CurrentRole { get; set; }
        public Employee? CurrentEmployee { get; set; }
        public string? CurrentSessionId => IsAuthenticated ? "session-1" : null;

        // Fake login method not used in these tests.
        public Task<OperationResult> LoginAsync(
            string employeeName,
            UserRole role,
            string? password = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Failure("Not used in test."));

        // Fake logout method returning success.
        public Task<OperationResult> LogoutAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Success());

        // Checks whether current role matches the required role while authenticated.
        public bool HasPermission(UserRole requiredRole) =>
            IsAuthenticated && CurrentRole == requiredRole;
    }

    // Fake ILogService storing info and error events in memory.
    private sealed class FakeLogService : ILogService
    {
        public List<(string ObjectType, string ActionType, string Description, int? ObjectId)> InfoEntries { get; } = [];
        public List<(string ObjectType, string ActionType, string Description, int? ObjectId)> ErrorEntries { get; } = [];

        // Records an informational log entry in memory.
        public Task<OperationResult> LogInfoAsync(
            string objectType,
            string actionType,
            string description,
            int? objectId = null,
            CancellationToken cancellationToken = default)
        {
            InfoEntries.Add((objectType, actionType, description, objectId));
            return Task.FromResult(OperationResult.Success());
        }

        // Records an error log entry in memory.
        public Task<OperationResult> LogErrorAsync(
            string objectType,
            string actionType,
            string description,
            int? objectId = null,
            CancellationToken cancellationToken = default)
        {
            ErrorEntries.Add((objectType, actionType, description, objectId));
            return Task.FromResult(OperationResult.Success());
        }

        // Returns an empty log list for fake service queries.
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetAllAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<LogEntry>>.Success([]));

        // Returns an empty log list for date-range queries.
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByDateRangeAsync(
            DateTime startDate,
            DateTime endDate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<LogEntry>>.Success([]));

        // Returns an empty log list for action-type queries.
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByActionTypeAsync(
            string actionType,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<LogEntry>>.Success([]));
    }

    // Fake IDrinkRepository supporting reads for export and writes for import.
    private sealed class FakeDrinkRepository(IReadOnlyList<Drink>? items = null) : IDrinkRepository
    {
        private readonly List<Drink> _items = items?.ToList() ?? [];
        public bool GetAllCalled { get; private set; }
        public List<Drink> AddedDrinks { get; } = [];

        // Returns all seeded and imported drinks and marks GetAllAsync as called.
        public Task<OperationResult<IReadOnlyList<Drink>>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            GetAllCalled = true;
            return Task.FromResult(OperationResult<IReadOnlyList<Drink>>.Success(_items));
        }

        // Returns drinks for availability queries in fake repository.
        public Task<OperationResult<IReadOnlyList<Drink>>> GetAvailableAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<Drink>>.Success(_items));

        // Returns a not-found result for ID lookups in fake repository.
        public Task<OperationResult<Drink>> GetByIdAsync(int drinkId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<Drink>.Failure("Not found."));

        // Delegates transactional drink insert to AddAsync.
        public Task<OperationResult<Drink>> AddAsync(Drink drink, object? transaction,
            CancellationToken cancellationToken = default) => AddAsync(drink, cancellationToken);

        // Adds a drink to the fake store and assigns a synthetic ID if needed.
        public Task<OperationResult<Drink>> AddAsync(Drink drink, CancellationToken cancellationToken = default)
        {
            // Assign a synthetic ID if none is set so callers see a saved drink.
            if (drink.Id <= 0)
            {
                drink.Id = _items.Count + 1;
            }

            _items.Add(drink);
            AddedDrinks.Add(drink);
            return Task.FromResult(OperationResult<Drink>.Success(drink));
        }

        // Stub update method returning success.
        public Task<OperationResult> UpdateAsync(Drink drink, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Success());

        // Stub active status update returning success.
        public Task<OperationResult> SetActiveStatusAsync(int drinkId, bool isActive, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Success());
    }

    // Fake ICustomerRepository supporting export reads, import writes, and assigning new IDs.
    private sealed class FakeCustomerRepository(IReadOnlyList<Customer>? items = null, int nextId = 1) : ICustomerRepository
    {
        private readonly List<Customer> _items = items?.ToList() ?? [];
        private int _nextId = nextId;
        public bool GetAllCalled { get; private set; }
        public List<Customer> AddedCustomers { get; } = [];

        // Returns all customers in the fake repository and marks GetAllAsync as called.
        public Task<IReadOnlyList<Customer>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            GetAllCalled = true;
            return Task.FromResult<IReadOnlyList<Customer>>(_items);
        }

        // Finds a customer by ID in memory.
        public Task<Customer?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.FirstOrDefault(c => c.Id == id));

        // Returns null for card-based customer lookup in fake repository.
        public Task<Customer?> GetByCardAsync(int cardId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Customer?>(null);

        // Adds a customer and assigns a new ID when none is set.
        public Task<int> AddAsync(Customer customer, CancellationToken cancellationToken = default)
        {
            // Assign and return a new database ID when customer.Id is not yet set.
            int assignedId = customer.Id > 0 ? customer.Id : _nextId++;
            customer.Id = assignedId;
            _items.Add(customer);
            AddedCustomers.Add(customer);
            return Task.FromResult(assignedId);
        }

        // Transaction overload for test fakes.
        public Task<int> AddAsync(
            Customer customer,
            object? transaction,
            CancellationToken cancellationToken = default) => AddAsync(customer, cancellationToken);

        // Stub customer update returning true.
        public Task<bool> UpdateAsync(Customer customer, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        // Keeps existing fake behavior without simulating SQLite transactions.
        public Task<bool> UpdateAsync(
            Customer customer,
            object? transaction,
            CancellationToken cancellationToken = default)
        {
            if (transaction is not null)
            {
                throw new NotSupportedException();
            }

            return UpdateAsync(customer, cancellationToken);
        }

        // Stub status update returning true.
        public Task<bool> SetActiveStatusAsync(int customerId, bool isActive, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    // Validation uses the destination's categories, not IDs inferred from imported customers.
    private sealed class FakeCategoryRepository : ICategoryRepository
    {
        private readonly CustomerCategory _category = new("Basic") { Id = 1 };

        public Task<IReadOnlyList<CustomerCategory>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CustomerCategory>>(new[] { _category });

        public Task<CustomerCategory?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult<CustomerCategory?>(id == _category.Id ? _category : null);

        public Task<int> AddAsync(CustomerCategory category, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> UpdateAsync(CustomerCategory category, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    // Fake ICardRepository supporting export reads and import writes.
    private sealed class FakeCardRepository(IReadOnlyList<LoyaltyCard>? items = null) : ICardRepository
    {
        private readonly List<LoyaltyCard> _items = items?.ToList() ?? [];
        public bool GetAllCalled { get; private set; }
        public List<LoyaltyCard> AddedCards { get; } = [];

        // Returns all cards in the fake repository and marks GetAllAsync as called.
        public Task<IReadOnlyList<LoyaltyCard>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            GetAllCalled = true;
            return Task.FromResult<IReadOnlyList<LoyaltyCard>>(_items);
        }

        // Finds a card by ID in memory.
        public Task<LoyaltyCard?> GetByIdAsync(int cardId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.FirstOrDefault(c => c.Id == cardId));

        // Returns cards belonging to the specified customer ID.
        public Task<IReadOnlyList<LoyaltyCard>> GetByCustomerIdAsync(int customerId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LoyaltyCard>>(_items.Where(c => c.CustomerId == customerId).ToList());

        // Regular card issuance mirrors SQLite: the input key is ignored.
        public Task<int> AddAsync(LoyaltyCard card, CancellationToken cancellationToken = default) =>
            InsertAsync(card, _items.Select(item => item.Id).DefaultIfEmpty(0).Max() + 1);

        private Task<int> InsertAsync(LoyaltyCard card, int assignedId)
        {
            if (assignedId <= 0 || _items.Any(item => item.Id == assignedId))
                throw new InvalidOperationException("Invalid or conflicting card ID.");

            card.Id = assignedId;
            _items.Add(card);
            AddedCards.Add(card);
            return Task.FromResult(assignedId);
        }

        public Task<int> AddWithExplicitIdAsync(LoyaltyCard card, int explicitId, object transaction,
            CancellationToken cancellationToken = default) => InsertAsync(card, explicitId);

        // Transaction overload from interface.
        public Task<int> AddAsync(
            LoyaltyCard card,
            object? transaction,
            CancellationToken cancellationToken = default) => AddAsync(card, cancellationToken);

        // Stub card status update returning true.
        public Task<bool> SetActiveStatusAsync(int cardId, bool isActive, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    // Fake IPurchaseRepository returning configured records for export.
    private sealed class FakePurchaseRepository(IReadOnlyList<Purchase>? items = null) : IPurchaseRepository
    {
        private readonly IReadOnlyList<Purchase> _items = items ?? [];
        public bool GetAllCalled { get; private set; }

        // Stub purchase insert returning success.
        public Task<OperationResult<Purchase>> AddAsync(
            Purchase purchase,
            object? transaction = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<Purchase>.Success(purchase));

        // Returns a not-found result for purchase ID lookups.
        public Task<OperationResult<Purchase>> GetByIdAsync(int purchaseId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<Purchase>.Failure("Not found."));

        // Returns an empty purchase list for customer history queries.
        public Task<OperationResult<IReadOnlyList<Purchase>>> GetByCustomerAsync(int customerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<Purchase>>.Success([]));

        // Returns all seeded purchases and marks GetAllAsync as called.
        public Task<OperationResult<IReadOnlyList<Purchase>>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            GetAllCalled = true;
            return Task.FromResult(OperationResult<IReadOnlyList<Purchase>>.Success(_items));
        }
    }

    // Fake ILogRepository returning configured entries for export.
    private sealed class FakeLogRepository(IReadOnlyList<LogEntry>? items = null) : ILogRepository
    {
        private readonly IReadOnlyList<LogEntry> _items = items ?? [];
        public bool GetAllCalled { get; private set; }

        // Stub log insert returning ID 1.
        public Task<int> AddAsync(LogEntry logEntry, CancellationToken cancellationToken = default) =>
            Task.FromResult(1);

        // Returns all seeded log entries and marks GetAllAsync as called.
        public Task<IReadOnlyList<LogEntry>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            GetAllCalled = true;
            return Task.FromResult(_items);
        }

        // Returns an empty log list for date-range queries.
        public Task<IReadOnlyList<LogEntry>> GetByDateRangeAsync(
            DateTime startDate,
            DateTime endDate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogEntry>>([]);

        // Returns an empty log list for action-type queries.
        public Task<IReadOnlyList<LogEntry>> GetByActionTypeAsync(
            string actionType,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogEntry>>([]);
    }
}