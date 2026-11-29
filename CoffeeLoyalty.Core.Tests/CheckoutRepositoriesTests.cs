// Overview of what is checked in this file:
// 1. Adding and querying walk-in and customer purchases.
// 2. Rejecting empty item lists and batch-inserting/reading purchase items.
// 3. Creating and incrementing per-card drink counters via upsert.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CheckoutRepositoriesTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for PurchaseRepository, PurchaseItemRepository, and UserDrinkRepository on SQLite.
public class CheckoutRepositoriesTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // Saves a walk-in purchase and a card purchase, then reads by ID, by customer, and as a list.
    // Both purchases get an ID; lookup by ID returns card and amount;
    // customer history has only that customer's card purchase; total in database is 2 purchases.
    [Fact]
    public async Task PurchaseRepository_AddAndQuery_WorksForWalkInAndCustomerPurchases()
    {
        // Create temporary SQLite test context and repository.
        await using TestSqliteContext db = await TestSqliteContext.CreateAsync();
        IPurchaseRepository repo = new PurchaseRepository(db.Factory);

        // Prepare one walk-in purchase and one purchase linked to customer card.
        Purchase walkInPurchase = new(
            employeeId: 1,
            totalAmount: 5.00m,
            bonusesSpent: 0,
            bonusesEarned: 0,
            cardId: null,
            timeStamp: DateTime.UtcNow.AddMinutes(-10));

        Purchase cardPurchase = new(
            employeeId: 1,
            totalAmount: 8.00m,
            bonusesSpent: 10,
            bonusesEarned: 40,
            cardId: db.CardId,
            timeStamp: DateTime.UtcNow);

        // Save both purchases and check generated IDs.
        OperationResult<Purchase> addWalkIn = await repo.AddAsync(walkInPurchase);
        OperationResult<Purchase> addCard = await repo.AddAsync(cardPurchase);
        Assert.True(addWalkIn.IsSuccess);
        Assert.True(addCard.IsSuccess);
        Assert.True(addWalkIn.Value!.Id > 0);
        Assert.True(addCard.Value!.Id > 0);

        // Check lookup by purchase ID returns expected card and amount.
        OperationResult<Purchase> byId = await repo.GetByIdAsync(addCard.Value.Id);
        Assert.True(byId.IsSuccess);
        Assert.Equal(db.CardId, byId.Value!.CardId);
        Assert.Equal(8.00m, byId.Value.TotalAmount);

        // Check customer history returns only the purchase for this customer.
        OperationResult<IReadOnlyList<Purchase>> byCustomer = await repo.GetByCustomerAsync(db.CustomerId);
        Assert.True(byCustomer.IsSuccess);
        Purchase customerReceipt = Assert.Single(byCustomer.Value!);
        Assert.Equal(addCard.Value.Id, customerReceipt.Id);

        // Check all purchases count is 2.
        OperationResult<IReadOnlyList<Purchase>> all = await repo.GetAllAsync();
        Assert.True(all.IsSuccess);
        Assert.Equal(2, all.Value!.Count);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Purchase Repository Add And Query Check",
        [
            ("Walk-in / Card IDs", $"{addWalkIn.Value.Id} / {addCard.Value.Id}", "SAVED OK"),
            ("By ID card / total", $"{byId.Value.CardId} / {byId.Value.TotalAmount:0.00}", "MATCHED OK"),
            ("Customer receipt ID", customerReceipt.Id.ToString(), "FILTERED OK"),
            ("Total purchases", all.Value.Count.ToString(), "COUNT 2 OK")
        ]));
    }

    // Tries to save an empty item list, then saves two line items and reads them by purchase ID.
    // Empty list is rejected; two items are saved and read in the same order with matching quantity and price.
    [Fact]
    public async Task PurchaseItemRepository_AddRangeAndGetByPurchaseId_PersistsLineItems()
    {
        // Create temporary SQLite test context and repositories.
        await using TestSqliteContext db = await TestSqliteContext.CreateAsync();
        IPurchaseRepository purchases = new PurchaseRepository(db.Factory);
        IPurchaseItemRepository itemsRepo = new PurchaseItemRepository(db.Factory);

        // Check empty line-item list is rejected.
        OperationResult emptyResult = await itemsRepo.AddRangeAsync([]);
        Assert.False(emptyResult.IsSuccess);

        // Create parent purchase header.
        OperationResult<Purchase> purchase = await purchases.AddAsync(new Purchase(
            employeeId: 1,
            totalAmount: 10.50m,
            bonusesSpent: 0,
            bonusesEarned: 50,
            cardId: db.CardId,
            timeStamp: DateTime.UtcNow));
        Assert.True(purchase.IsSuccess);

        // Prepare two line items for the purchase.
        PurchaseItem[] lineItems =
        [
            new(purchaseId: purchase.Value!.Id, drinkId: db.EspressoId, quantity: 2, unitPrice: 2.50m),
            new(purchaseId: purchase.Value.Id, drinkId: db.LatteId, quantity: 1, unitPrice: 5.50m)
        ];

        // Save line items and read them back by purchase ID.
        OperationResult addRange = await itemsRepo.AddRangeAsync(lineItems);
        Assert.True(addRange.IsSuccess);

        OperationResult<IReadOnlyList<PurchaseItem>> saved = await itemsRepo.GetByPurchaseIdAsync(purchase.Value.Id);
        Assert.True(saved.IsSuccess);
        Assert.Equal(2, saved.Value!.Count);
        Assert.Equal(2, saved.Value[0].Quantity);
        Assert.Equal(5.50m, saved.Value[1].UnitPrice);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Purchase Item Repository Batch Insert Check",
        [
            ("Empty list rejected", (!emptyResult.IsSuccess).ToString(), "REJECTED OK"),
            ("Batch insert result", addRange.IsSuccess.ToString(), "SAVED OK"),
            ("Saved items count", saved.Value.Count.ToString(), "COUNT 2 OK"),
            ("Item 1 qty / Item 2 price", $"{saved.Value[0].Quantity} / {saved.Value[1].UnitPrice:0.00}", "MATCHED OK")
        ]));
    }

    // Calls UpsertQuantity twice for one card and drink (+1, then +3) and reads customer counters.
    // First call creates counter = 1, second increases it to 4;
    // customer query returns one counter with accumulated quantity.
    [Fact]
    public async Task UserDrinkRepository_UpsertQuantity_InsertsAndIncrementsCounters()
    {
        // Create temporary SQLite test context and UserDrink repository.
        await using TestSqliteContext db = await TestSqliteContext.CreateAsync();
        IUserDrinkRepository userDrinks = new UserDrinkRepository(db.Factory);

        // First upsert creates counter row with quantity 1.
        OperationResult<UserDrink> first = await userDrinks.UpsertQuantityAsync(
            cardId: db.CardId,
            drinkId: db.EspressoId,
            quantityDelta: 1);
        Assert.True(first.IsSuccess);
        Assert.Equal(1, first.Value!.Quantity);

        // Second upsert adds 3 to reach quantity 4.
        OperationResult<UserDrink> second = await userDrinks.UpsertQuantityAsync(
            cardId: db.CardId,
            drinkId: db.EspressoId,
            quantityDelta: 3);
        Assert.True(second.IsSuccess);
        Assert.Equal(4, second.Value!.Quantity);

        // Check counter returned by customer ID has drink ID and quantity 4.
        OperationResult<IReadOnlyList<UserDrink>> byCustomer = await userDrinks.GetByCustomerIdAsync(db.CustomerId);
        Assert.True(byCustomer.IsSuccess);
        UserDrink counter = Assert.Single(byCustomer.Value!);
        Assert.Equal(db.EspressoId, counter.DrinkId);
        Assert.Equal(4, counter.Quantity);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("User Drink Counter Upsert Check",
        [
            ("First upsert qty", first.Value.Quantity.ToString(), "CREATED OK"),
            ("Second upsert qty", second.Value.Quantity.ToString(), "INCREMENTED OK"),
            ("Customer counter drink ID", counter.DrinkId.ToString(), "MATCHED OK"),
            ("Final counter qty", counter.Quantity.ToString(), "TOTAL 4 OK")
        ]));
    }

    // Temporary SQLite database with all project schemas and seed data (customer, card, employee, two drinks).
    private sealed class TestSqliteContext : IAsyncDisposable
    {
        // Path to temporary SQLite database file.
        private readonly string _dbPath;

        // Connection factory for the test database.
        public SqliteConnectionFactory Factory { get; }

        // Seeded customer ID.
        public int CustomerId { get; } = 10;

        // Seeded loyalty card ID.
        public int CardId { get; } = 100;

        // Seeded Espresso drink ID.
        public int EspressoId { get; } = 1;

        // Seeded Latte drink ID.
        public int LatteId { get; } = 2;

        // Stores path and connection factory for the temporary database.
        private TestSqliteContext(string dbPath, SqliteConnectionFactory factory)
        {
            _dbPath = dbPath;
            Factory = factory;
        }

        // Creates temporary SQLite database, loads all schemas, and inserts seed rows.
        public static async Task<TestSqliteContext> CreateAsync()
        {
            string path = Path.Combine(Path.GetTempPath(), $"coffeeloyalty_repo_{Guid.NewGuid():N}.db");
            SqliteConnectionFactory factory = new(path);

            await using SqliteConnection connection = factory.OpenConnection();
            string[] schemas =
            [
                "CategoriesSchema.sql",
                "CustomersSchema.sql",
                "CardsSchema.sql",
                "EmployeesSchema.sql",
                "DrinksSchema.sql",
                "PurchasesSchema.sql",
                "PurchaseItemSchema.sql",
                "UserDrinkSchema.sql",
                "LogsSchema.sql"
            ];

            // Run each embedded SQL schema script.
            foreach (string schema in schemas)
            {
                using Stream stream = typeof(DatabaseInitializer).Assembly
                    .GetManifestResourceStream($"CoffeeLoyalty.Core.data.schemas.{schema}")!;
                using StreamReader reader = new(stream);
                await using SqliteCommand cmd = connection.CreateCommand();
                cmd.CommandText = await reader.ReadToEndAsync();
                await cmd.ExecuteNonQueryAsync();
            }

            // Seed initial category, employee, drinks, customer, and card.
            await using SqliteCommand seed = connection.CreateCommand();
            seed.CommandText = """
                INSERT INTO CATEGORIES (categoryID, categoryName, bonusAccrualRate, upgradeThreshold)
                VALUES (1, 'General', 5.0, 0);
                INSERT INTO EMPLOYEES (employeeID, employeeName, employeeRole, employeePassword, isActive)
                VALUES (1, 'Barista', 'Cashier', 'hash', 1);
                INSERT INTO DRINKS (drinkID, drinkName, drinkPrice, drinkType, isActive)
                VALUES
                    (1, 'Espresso', 2.50, 'Coffee', 1),
                    (2, 'Latte', 5.50, 'Coffee', 1);
                INSERT INTO CUSTOMERS (customerID, categoryID, customerName, bonusBalance, isActive, timeStamp)
                VALUES (10, 1, 'Client One', 25, 1, '2026-01-01T00:00:00Z');
                INSERT INTO CARDS (cardID, customerID, isActive)
                VALUES (100, 10, 1);
                """;
            await seed.ExecuteNonQueryAsync();

            return new TestSqliteContext(path, factory);
        }

        // Clears SQLite connection pool and deletes the temporary database file.
        public ValueTask DisposeAsync()
        {
            TestDatabasePool.Clear(_dbPath);
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }

            return ValueTask.CompletedTask;
        }
    }
}