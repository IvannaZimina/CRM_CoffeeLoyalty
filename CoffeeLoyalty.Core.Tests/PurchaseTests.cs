// Overview of what is checked in this file:
// 1. Purchase model validation and walk-in vs. card orders.
// 2. PurchaseRepository persistence, lookup, and NOT_FOUND handling.
// 3. Walk-in checkout receipt and line items.
// 4. Loyalty-card checkout bonuses, balance, and drink counters.
// 5. Full transaction rollback on line-item insert failure.
// 6. Denying unauthenticated checkout with UNAUTHENTICATED.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.PurchaseTests" --logger "console;verbosity=detailed"

using System.IO;

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using CoffeeLoyalty.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Unit and integration tests covering the Purchases section:
// 1) Purchase domain model validation and walk-in vs. card-linked initialization,
// 2) PurchaseRepository SQLite persistence and lookup queries,
// 3) PurchaseService end-to-end checkout, bonus updates, drink counters, and atomic rollback.
public class PurchaseTests // Defines test class for Purchase model, repository, and service
{
    private readonly ITestOutputHelper _output; // Stores xUnit output helper for printing summary tables

    public PurchaseTests(ITestOutputHelper output) // Initializes PurchaseTests with test output helper
    {
        _output = output; // Assigns xUnit console output helper
    }

    // Tests Purchase domain model constructors and property guards for both walk-in and loyalty-card orders.
    [Fact] // Marks method as an xUnit fact test
    public void PurchaseModel_ValidatesFields_AndSupportsWalkInAndCard() // Verifies Purchase constructor invariants and walk-in vs. card fields
    {
        // Arrange: capture a reference timestamp for receipt creation.
        DateTime now = DateTime.UtcNow; // Captures current UTC timestamp

        // Act: construct a walk-in receipt where CardId is omitted (null).
        Purchase walkIn = new( // Creates walk-in purchase without a loyalty card
            employeeId: 2, // Sets cashier/employee ID 2
            totalAmount: 6.50m, // Sets total receipt amount to 6.50
            bonusesSpent: 0, // Sets spent bonuses to 0
            bonusesEarned: 0, // Sets earned bonuses to 0
            cardId: null, // Leaves CardId null for walk-in customer
            timeStamp: now); // Sets receipt timestamp

        // Assert: verify walk-in receipt stores null CardId and exact monetary/employee values.
        Assert.Null(walkIn.CardId); // Asserts walk-in purchase has null CardId
        Assert.Equal(2, walkIn.EmployeeId); // Asserts EmployeeId is 2
        Assert.Equal(6.50m, walkIn.TotalAmount); // Asserts TotalAmount is 6.50

        // Act: construct a card-linked receipt with redeemed and earned loyalty points.
        Purchase withCard = new( // Creates loyalty-card purchase with spent and earned bonuses
            employeeId: 2, // Sets employee ID 2
            totalAmount: 4.00m, // Sets total amount to 4.00
            bonusesSpent: 10, // Sets spent bonuses to 10
            bonusesEarned: 20, // Sets earned bonuses to 20
            cardId: 15, // Sets loyalty card ID to 15
            timeStamp: now); // Sets receipt timestamp

        // Assert: verify loyalty card ID and bonus fields are preserved.
        Assert.Equal(15, withCard.CardId); // Asserts CardId is 15
        Assert.Equal(10, withCard.BonusesSpent); // Asserts BonusesSpent is 10
        Assert.Equal(20, withCard.BonusesEarned); // Asserts BonusesEarned is 20

        // Assert: verify domain invariants reject non-positive IDs and negative amounts/bonuses.
        ArgumentOutOfRangeException badEmpEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(0, 5.00m, 0, 0)); // Asserts employeeId <= 0 throws ArgumentOutOfRangeException
        ArgumentOutOfRangeException negAmountEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(2, -1.00m, 0, 0)); // Asserts negative totalAmount throws ArgumentOutOfRangeException
        ArgumentOutOfRangeException negSpentEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(2, 5.00m, -5, 0)); // Asserts negative bonusesSpent throws ArgumentOutOfRangeException
        ArgumentOutOfRangeException negEarnedEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(2, 5.00m, 0, -5)); // Asserts negative bonusesEarned throws ArgumentOutOfRangeException
        ArgumentOutOfRangeException badCardEx = Assert.Throws<ArgumentOutOfRangeException>(() => new Purchase(2, 5.00m, 0, 0, cardId: 0)); // Asserts non-positive cardId throws ArgumentOutOfRangeException
        int invalidCasesChecked = new object[] { badEmpEx, negAmountEx, negSpentEx, negEarnedEx, badCardEx }.Length; // Counts invalid constructor guard cases verified

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Purchase model invariants: walk-in keeps null CardId, card order stores bonuses, invalid inputs throw", // Explains what this test checks above the table
            [
                ("Walk-in purchase CardId", walkIn.CardId?.ToString() ?? "null", "null (no loyalty card)"), // Records walk-in CardId
                ("Walk-in EmployeeId & TotalAmount", $"{walkIn.EmployeeId} / {walkIn.TotalAmount:F2}", "2 / 6.50"), // Records walk-in employee and amount
                ("Card purchase CardId", withCard.CardId?.ToString() ?? "null", "15 (linked card)"), // Records card-linked CardId
                ("Card bonuses spent / earned", $"{withCard.BonusesSpent} / {withCard.BonusesEarned}", "10 / 20"), // Records spent and earned bonuses
                ("Invalid constructor cases rejected", $"{invalidCasesChecked} / 5", "All threw ArgumentOutOfRangeException") // Records rejected invalid inputs
            ]));
    }

    // Tests PurchaseRepository SQLite persistence, primary key assignment, ID lookup, and NOT_FOUND handling.
    [Fact] // Marks method as an xUnit fact test
    public async Task PurchaseRepository_PersistsAndQueriesHeaders() // Verifies saving a purchase header, reading it by ID, and handling missing IDs
    {
        // Arrange: create an isolated SQLite database with seeded employee, card, and customer rows.
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier); // Creates temporary SQLite fixture as Cashier
        IPurchaseRepository repo = db.Purchases; // Gets PurchaseRepository interface reference

        Purchase purchase = new( // Creates purchase header with spent and earned bonuses
            employeeId: db.EmployeeId, // Uses seeded employee ID
            totalAmount: 9.00m, // Sets total amount to 9.00
            bonusesSpent: 5, // Sets spent bonuses to 5
            bonusesEarned: 45, // Sets earned bonuses to 45
            cardId: db.CardId, // Links to seeded loyalty card ID
            timeStamp: DateTime.UtcNow); // Sets UTC timestamp

        // Act: insert the purchase header into the PURCHASES table.
        OperationResult<Purchase> addResult = await repo.AddAsync(purchase); // Inserts purchase header into SQLite

        // Assert: verify insertion succeeded and SQLite generated a positive row ID.
        Assert.True(addResult.IsSuccess); // Asserts AddAsync succeeded
        Assert.True(addResult.Value!.Id > 0); // Asserts generated purchase ID is positive

        int purchaseId = addResult.Value.Id; // Stores generated purchase ID

        // Act: retrieve the newly saved purchase header by its generated primary key.
        OperationResult<Purchase> fetched = await repo.GetByIdAsync(purchaseId); // Reads purchase back by ID

        // Assert: verify all persisted columns round-trip accurately from SQLite.
        Assert.True(fetched.IsSuccess); // Asserts lookup succeeded
        Assert.Equal(9.00m, fetched.Value!.TotalAmount); // Asserts TotalAmount round-tripped as 9.00
        Assert.Equal(5, fetched.Value.BonusesSpent); // Asserts BonusesSpent round-tripped as 5
        Assert.Equal(45, fetched.Value.BonusesEarned); // Asserts BonusesEarned round-tripped as 45

        // Act & Assert: query a non-existent purchase ID and verify NOT_FOUND failure result.
        OperationResult<Purchase> missing = await repo.GetByIdAsync(99999); // Queries non-existent purchase ID 99999
        Assert.False(missing.IsSuccess); // Asserts lookup of missing ID failed
        Assert.Equal("NOT_FOUND", missing.ErrorCode); // Asserts error code is NOT_FOUND

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "PurchaseRepository persistence: header saved with generated ID, read back accurately, missing ID returns NOT_FOUND", // Explains what this test checks above the table
            [
                ("Whether AddAsync saved purchase header", addResult.IsSuccess.ToString(), $"True (ID = {purchaseId})"), // Records insert result and ID
                ("Persisted TotalAmount / Bonuses", $"{fetched.Value.TotalAmount:F2} (-{fetched.Value.BonusesSpent}/+{fetched.Value.BonusesEarned})", "9.00 (-5/+45) saved"), // Records persisted values
                ("Error code for non-existent ID 99999", missing.ErrorCode ?? "none", "NOT_FOUND") // Records missing lookup error code
            ]));
    }

    // Tests end-to-end walk-in checkout through PurchaseService without a loyalty card.
    [Fact] // Marks method as an xUnit fact test
    public async Task PurchaseService_WalkInCheckout_CreatesReceiptAndItems() // Verifies walk-in checkout creates receipt and line items without customer or bonuses
    {
        // Arrange: spin up test database with an active Cashier session and two Espresso items in the cart.
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier); // Creates temporary SQLite fixture as Cashier

        PurchaseRequest request = new( // Builds walk-in checkout request with 2 Espresso items
            employeeId: db.EmployeeId, // Sets cashier ID
            items: [new CartItem(db.Espresso, 2)]); // Adds 2x Espresso (2.50 each)

        // Act: execute full checkout workflow.
        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request); // Processes walk-in purchase

        // Assert: verify receipt summary reflects 2 * 2.50 = 5.00 total and no loyalty bonus activity.
        Assert.True(result.IsSuccess, result.ErrorMessage); // Asserts checkout succeeded
        Assert.True(result.PurchaseId > 0); // Asserts purchase receipt ID was created
        Assert.Equal(5.00m, result.TotalAmount); // Asserts total amount is 5.00
        Assert.Equal(0, result.BonusesSpent); // Asserts no bonuses were spent
        Assert.Equal(0, result.BonusesEarned); // Asserts no bonuses were earned
        Assert.Null(result.CustomerName); // Asserts walk-in receipt has no customer name

        // Assert: verify corresponding receipt line item was written to PURCHASE_ITEM.
        OperationResult<IReadOnlyList<PurchaseItem>> items = // Loads line items for created purchase
            await db.PurchaseItems.GetByPurchaseIdAsync(result.PurchaseId); // Queries PURCHASE_ITEM by purchase ID
        Assert.True(items.IsSuccess); // Asserts line-item query succeeded
        PurchaseItem line = Assert.Single(items.Value!); // Asserts single line item exists
        Assert.Equal(db.Espresso.Id, line.DrinkId); // Asserts DrinkId matches Espresso
        Assert.Equal(2, line.Quantity); // Asserts Quantity is 2
        Assert.Equal(2.50m, line.UnitPrice); // Asserts UnitPrice is 2.50

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Walk-in checkout: receipt (5.00) and PURCHASE_ITEM line created without customer or loyalty bonuses", // Explains what this test checks above the table
            [
                ("Whether walk-in checkout succeeded", result.IsSuccess.ToString(), $"True (Purchase #{result.PurchaseId})"), // Records checkout status and ID
                ("Total amount & bonuses (spent/earned)", $"{result.TotalAmount:F2} ({result.BonusesSpent}/{result.BonusesEarned})", "5.00 (0/0)"), // Records total and bonuses
                ("CustomerName on walk-in receipt", result.CustomerName ?? "null", "null (walk-in order)"), // Records null customer name
                ("PURCHASE_ITEM saved for Espresso", $"drinkId={line.DrinkId}, qty={line.Quantity}, price={line.UnitPrice:F2}", $"{items.Value.Count} line item saved") // Records persisted line item
            ]));
    }

    // Tests end-to-end loyalty-card checkout: awards bonus points, updates customer balance, and increments USER_DRINK.
    [Fact] // Marks method as an xUnit fact test
    public async Task PurchaseService_CardCheckout_UpdatesBonusBalanceAndDrinkCounter() // Verifies card checkout awards bonuses, updates customer balance, and increments USER_DRINK
    {
        // Arrange: prepare a cart with 2 Lattes (2 * 4.00 = 8.00) linked to the seeded customer's loyalty card.
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier); // Creates temporary SQLite fixture as Cashier

        PurchaseRequest request = new( // Builds loyalty-card purchase request for 2 Lattes
            employeeId: db.EmployeeId, // Sets cashier ID
            items: [new CartItem(db.Latte, 2)], // Adds 2x Latte (4.00 each)
            bonusesToSpend: 0, // Sets bonuses spent to 0
            cardId: db.CardId); // Links seeded loyalty card ID 100

        // Act: process checkout with the active loyalty card.
        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request); // Processes card-linked purchase

        // Assert: verify receipt result includes customer display name, total amount, and earned bonuses.
        Assert.True(result.IsSuccess, result.ErrorMessage); // Asserts checkout succeeded
        Assert.Equal("Test Customer", result.CustomerName); // Asserts customer name matches seeded customer
        Assert.Equal(8.00m, result.TotalAmount); // Asserts total amount is 8.00
        Assert.True(result.BonusesEarned > 0); // Asserts bonus points were earned
        Assert.Equal(db.InitialBonus + result.BonusesEarned, result.UpdatedBonusBalance); // Asserts updated balance equals initial + earned

        // Assert: verify the customer's persisted bonus balance in CUSTOMERS matches the receipt summary.
        Customer? customer = await db.Customers.GetByIdAsync(db.CustomerId); // Reloads customer from database
        Assert.NotNull(customer); // Asserts customer exists
        Assert.Equal(result.UpdatedBonusBalance, customer!.BonusBalance); // Asserts persisted BonusBalance matches receipt

        // Assert: verify USER_DRINK counter recorded 2 units of Latte for this customer.
        OperationResult<IReadOnlyList<UserDrink>> counters = // Loads USER_DRINK rows for customer
            await db.UserDrinks.GetByCustomerIdAsync(db.CustomerId); // Queries USER_DRINK by customer ID
        Assert.True(counters.IsSuccess); // Asserts USER_DRINK query succeeded
        UserDrink counter = Assert.Single(counters.Value!); // Asserts single counter row exists
        Assert.Equal(db.Latte.Id, counter.DrinkId); // Asserts DrinkId matches Latte
        Assert.Equal(2, counter.Quantity); // Asserts Quantity counter is 2

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Loyalty-card checkout: bonuses earned, customer balance updated in DB, and USER_DRINK counter incremented", // Explains what this test checks above the table
            [
                ("Customer & total amount on receipt", $"{result.CustomerName} — {result.TotalAmount:F2}", "Test Customer — 8.00"), // Records customer and total
                ("Bonuses earned & new balance", $"+{result.BonusesEarned} -> {result.UpdatedBonusBalance}", $"From {db.InitialBonus} to {customer.BonusBalance} in DB"), // Records earned points and balance
                ("USER_DRINK counter for Latte", $"drinkId={counter.DrinkId}, qty={counter.Quantity}", $"{counters.Value.Count} counter updated to 2") // Records USER_DRINK counter
            ]));
    }

    // Tests transaction atomicity: if saving line items fails mid-checkout, the purchase header and bonus balance roll back.
    [Fact] // Marks method as an xUnit fact test
    public async Task PurchaseService_WhenItemInsertFails_RollsBackEntireTransaction() // Verifies failed PURCHASE_ITEM insert rolls back purchase header and bonus balance
    {
        // Arrange: attach a SQLite trigger that aborts any INSERT into PURCHASE_ITEM.
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(UserRole.Cashier); // Creates temporary SQLite fixture as Cashier
        db.ExecuteSql("CREATE TRIGGER fail_item_insert BEFORE INSERT ON PURCHASE_ITEM BEGIN SELECT RAISE(ABORT, 'forced failure'); END;"); // Adds SQLite trigger that aborts PURCHASE_ITEM inserts

        PurchaseRequest request = new( // Builds card checkout request that will fail during line-item insert
            employeeId: db.EmployeeId, // Sets cashier ID
            items: [new CartItem(db.Espresso, 1)], // Adds 1x Espresso
            cardId: db.CardId); // Links seeded loyalty card ID 100

        // Act: attempt checkout while line-item insertion is rigged to fail.
        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request); // Attempts checkout with failing trigger

        // Assert: verify checkout reports failure.
        Assert.False(result.IsSuccess); // Asserts checkout failed

        // Assert: verify the transaction rolled back and no orphaned header exists in PURCHASES.
        OperationResult<IReadOnlyList<Purchase>> purchases = await db.Purchases.GetAllAsync(); // Loads all rows from PURCHASES
        Assert.True(purchases.IsSuccess); // Asserts PURCHASES query succeeded
        Assert.Empty(purchases.Value!); // Asserts no purchase header remained after rollback

        // Assert: verify the customer's bonus balance remained unchanged at its initial value.
        Customer? customer = await db.Customers.GetByIdAsync(db.CustomerId); // Reloads customer from database
        Assert.NotNull(customer); // Asserts customer exists
        Assert.Equal(db.InitialBonus, customer!.BonusBalance); // Asserts bonus balance stayed at initial value

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "PURCHASE_ITEM insert failure: full transaction rolled back, zero purchases saved, bonus balance unchanged", // Explains what this test checks above the table
            [
                ("Whether checkout failed as expected", (!result.IsSuccess).ToString(), "True (checkout failed)"), // Records failed checkout
                ("Purchase headers left in PURCHASES", purchases.Value.Count.ToString(), "0 (rolled back)"), // Records remaining purchase count
                ("Customer bonus balance (initial / after)", $"{db.InitialBonus} / {customer.BonusBalance}", (customer.BonusBalance == db.InitialBonus).ToString() + " (unchanged)") // Records bonus balance rollback check
            ]));
    }

    // Tests access control in PurchaseService when no employee session is signed in.
    [Fact] // Marks method as an xUnit fact test
    public async Task PurchaseService_Unauthenticated_DeniesCheckout() // Verifies checkout without an active employee session fails with UNAUTHENTICATED
    {
        // Arrange: create test environment with role = null (logged-out session).
        await using PurchaseTestDb db = await PurchaseTestDb.CreateAsync(null); // Creates fixture with no signed-in employee

        PurchaseRequest request = new( // Builds sample checkout request
            employeeId: db.EmployeeId, // Sets employee ID
            items: [new CartItem(db.Espresso, 1)]); // Adds 1x Espresso

        // Act: attempt to process a purchase without an active employee session.
        PurchaseResult result = await db.Service.ProcessPurchaseAsync(request); // Attempts checkout while logged out

        // Assert: verify checkout is rejected with UNAUTHENTICATED error code.
        Assert.False(result.IsSuccess); // Asserts checkout was denied
        Assert.Equal("UNAUTHENTICATED", result.ErrorCode); // Asserts error code is UNAUTHENTICATED

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Unauthenticated session attempting checkout: ProcessPurchaseAsync rejected with UNAUTHENTICATED", // Explains what this test checks above the table
            [
                ("Whether checkout was blocked", (!result.IsSuccess).ToString(), "True (logged out)"), // Records blocked checkout
                ("Error code returned for missing session", result.ErrorCode ?? "none", "UNAUTHENTICATED") // Records UNAUTHENTICATED error code
            ]));
    }

    // Temporary file-backed SQLite fixture wiring all repositories, session state, and PurchaseService.
    private sealed class PurchaseTestDb : IAsyncDisposable // Manages isolated SQLite database, seed data, repositories, and PurchaseService
    {
        private readonly string _dbPath; // Temporary SQLite file path
        private readonly SqliteConnectionFactory _factory; // SQLite connection factory for temporary database

        public PurchaseRepository Purchases { get; } // Gets PurchaseRepository instance
        public PurchaseItemRepository PurchaseItems { get; } // Gets PurchaseItemRepository instance
        public UserDrinkRepository UserDrinks { get; } // Gets UserDrinkRepository instance
        public CustomerRepository Customers { get; } // Gets CustomerRepository instance
        public IPurchaseService Service { get; } // Gets PurchaseService instance

        public Drink Espresso { get; } // Gets seeded Espresso drink model
        public Drink Latte { get; } // Gets seeded Latte drink model
        public int CustomerId { get; } = 10; // Seeded customer ID
        public int CardId { get; } = 100; // Seeded loyalty card ID
        public int EmployeeId { get; } = 7; // Seeded employee ID
        public int InitialBonus { get; } = 30; // Seeded initial customer bonus balance

        private PurchaseTestDb( // Private constructor initializing fixture fields
            string dbPath, // Temporary DB path
            SqliteConnectionFactory factory, // SQLite connection factory
            PurchaseRepository purchases, // Purchase repository
            PurchaseItemRepository purchaseItems, // PurchaseItem repository
            UserDrinkRepository userDrinks, // UserDrink repository
            CustomerRepository customers, // Customer repository
            IPurchaseService service, // Purchase service
            Drink espresso, // Seeded Espresso drink
            Drink latte) // Seeded Latte drink
        {
            _dbPath = dbPath; // Stores temporary DB path
            _factory = factory; // Stores connection factory
            Purchases = purchases; // Stores PurchaseRepository
            PurchaseItems = purchaseItems; // Stores PurchaseItemRepository
            UserDrinks = userDrinks; // Stores UserDrinkRepository
            Customers = customers; // Stores CustomerRepository
            Service = service; // Stores PurchaseService
            Espresso = espresso; // Stores Espresso reference
            Latte = latte; // Stores Latte reference
        }

        // Creates a fresh SQLite database file, runs all DDL schemas, seeds test entities, and builds PurchaseService.
        public static async Task<PurchaseTestDb> CreateAsync(UserRole? role) // Builds isolated SQLite database and wires service for test role
        {
            string path = Path.Combine( // Builds unique temporary SQLite file path
                Path.GetTempPath(), // Uses OS temp directory
                $"coffeeloyalty_purchases_{Guid.NewGuid():N}.db"); // Generates unique DB file name

            SqliteConnectionFactory factory = new(path); // Creates connection factory for temporary SQLite DB

            await using (SqliteConnection connection = factory.OpenConnection()) // Opens connection to create tables and seed data
            {
                // Execute all embedded SQL table schemas in the same order as DatabaseInitializer.
                string[] schemas = // Ordered list of embedded SQL schema scripts
                [
                    "CategoriesSchema.sql", // Categories table schema
                    "CustomersSchema.sql", // Customers table schema
                    "CardsSchema.sql", // Cards table schema
                    "EmployeesSchema.sql", // Employees table schema
                    "PurchasesSchema.sql", // Purchases table schema
                    "DrinksSchema.sql", // Drinks table schema
                    "PurchaseItemSchema.sql", // PurchaseItem table schema
                    "UserDrinkSchema.sql", // UserDrink table schema
                    "LogsSchema.sql" // Logs table schema
                ];

                foreach (string schema in schemas) // Applies each embedded SQL schema in order
                {
                    using Stream stream = typeof(DatabaseInitializer).Assembly // Gets assembly containing embedded schemas
                        .GetManifestResourceStream($"CoffeeLoyalty.Core.data.schemas.{schema}")!; // Opens schema resource stream
                    using StreamReader reader = new(stream); // Creates stream reader for SQL text
                    await using SqliteCommand cmd = connection.CreateCommand(); // Creates SQLite command
                    cmd.CommandText = await reader.ReadToEndAsync(); // Loads schema DDL script
                    await cmd.ExecuteNonQueryAsync(); // Executes DDL against temporary DB
                }

                // Seed baseline category, cashier employee, two active drinks, a customer with 30 bonuses, and an active card.
                await using SqliteCommand seed = connection.CreateCommand(); // Creates command to insert baseline test data
                seed.CommandText = """
                    INSERT INTO CATEGORIES (categoryID, categoryName, bonusAccrualRate, upgradeThreshold)
                    VALUES (1, 'General', 5.0, 0);
                    INSERT INTO EMPLOYEES (employeeID, employeeName, employeeRole, employeePassword, isActive)
                    VALUES (7, 'Barista', 'Cashier', 'unused-hash', 1);
                    INSERT INTO DRINKS (drinkID, drinkName, drinkPrice, drinkType, isActive)
                    VALUES
                        (1, 'Espresso', 2.50, 'Coffee', 1),
                        (2, 'Latte', 4.00, 'Coffee', 1);
                    INSERT INTO CUSTOMERS (customerID, categoryID, customerName, bonusBalance, isActive, timeStamp)
                    VALUES (10, 1, 'Test Customer', 30, 1, '2026-01-01T00:00:00Z');
                    INSERT INTO CARDS (cardID, customerID, isActive)
                    VALUES (100, 10, 1);
                    """; // Inserts baseline category, employee, drinks, customer, and loyalty card
                await seed.ExecuteNonQueryAsync(); // Executes seed SQL statements
            }

            // Wire real SQLite repositories and domain services around the temporary database.
            PurchaseRepository purchases = new(factory); // Creates PurchaseRepository
            PurchaseItemRepository purchaseItems = new(factory); // Creates PurchaseItemRepository
            UserDrinkRepository userDrinks = new(factory); // Creates UserDrinkRepository
            DrinkRepository drinks = new(factory); // Creates DrinkRepository
            CardRepository cards = new(factory); // Creates CardRepository
            CustomerRepository customers = new(factory); // Creates CustomerRepository
            LogRepository logs = new(factory); // Creates LogRepository

            EmployeeSession session = new(); // Creates employee session instance
            if (role.HasValue) // Signs in employee when a role is provided
            {
                session.SetCurrentEmployee(new Employee("Barista", role.Value) { Id = 7 }); // Sets active employee in session
            }

            LogService logService = new(logs, session); // Creates LogService
            AuthService authService = new(new EmployeeRepository(factory), logService, session); // Creates AuthService
            BonusService bonusService = new(); // Creates BonusService

            IPurchaseService service = new PurchaseService( // Wires PurchaseService with real repositories and services
                purchases, // Purchase repository
                purchaseItems, // PurchaseItem repository
                userDrinks, // UserDrink repository
                drinks, // Drink repository
                cards, // Card repository
                customers, // Customer repository
                bonusService, // Bonus calculation service
                authService, // Authentication service
                logService, // Audit logging service
                factory); // SQLite connection factory

            Drink espresso = new("Espresso", 2.50m, "Coffee", true, null) { Id = 1 }; // Seeded Espresso model
            Drink latte = new("Latte", 4.00m, "Coffee", true, null) { Id = 2 }; // Seeded Latte model

            return new PurchaseTestDb( // Returns initialized test fixture
                path, // Temporary DB path
                factory, // Connection factory
                purchases, // Purchase repository
                purchaseItems, // PurchaseItem repository
                userDrinks, // UserDrink repository
                customers, // Customer repository
                service, // Purchase service
                espresso, // Espresso model
                latte); // Latte model
        }

        // Executes raw SQL statements (such as test triggers) directly against the temporary database.
        public void ExecuteSql(string sql) // Executes arbitrary SQL statement on temporary database
        {
            using SqliteConnection connection = _factory.OpenConnection(); // Opens SQLite connection
            using SqliteCommand command = connection.CreateCommand(); // Creates SQLite command
            command.CommandText = sql; // Assigns SQL text
            command.ExecuteNonQuery(); // Executes SQL statement
        }

        // Releases SQLite connection pools and deletes the temporary database file after each test.
        public ValueTask DisposeAsync() // Cleans up connection pool and temporary SQLite file
        {
            TestDatabasePool.Clear(_dbPath); // Clears pooled connections for temporary file
            if (File.Exists(_dbPath)) // Checks if temporary file exists
            {
                File.Delete(_dbPath); // Deletes temporary SQLite file
            }

            return ValueTask.CompletedTask; // Returns completed ValueTask
        }
    }
}
