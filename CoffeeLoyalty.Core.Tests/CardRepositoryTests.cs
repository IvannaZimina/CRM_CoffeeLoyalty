// Overview of what is checked in this file:
// 1. Adds a card and reads it by ID; checks generated ID, saved row, CustomerId, and default active status.
// 2. Adds an active and a blocked card; checks customer cards, all cards, active/blocked flags, ownership, and unknown customer 999.
// 3. Blocks and reactivates a card; checks status changes and false results for missing IDs 999 and 0.
// 4. Queries missing IDs and empty collections; checks null results and empty lists.
// 5. Adds a card for missing customer 999999; checks SQLite foreign key error 19 and empty cards table.
// 6. Adds a card in a transaction and commits; checks card is saved and linked to customer.
// 7. Adds a card in a transaction and rolls back; checks card is not saved.
// 8. Adds a customer and card in one transaction and rolls back; checks neither is saved.
// 9. Passes a non-SQLite transaction object; checks ArgumentException, resource error message, and empty cards table.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CardRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for CardRepository on real CATEGORIES, CUSTOMERS, and CARDS schemas.
public class CardRepositoryTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // Adds a customer card and reads it by ID.
    // ID is generated and set on the card, CustomerId matches, and a new card is active by default.
    [Fact]
    public async Task AddAndGetCard_ReturnsSavedValues()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Create and save a new loyalty card for the test customer.
            LoyaltyCard card = new(customerId);
            int id = await cards.AddAsync(card);
            LoyaltyCard? saved = await cards.GetByIdAsync(id);

            // Check generated ID, saved record, owner ID, and default active flag.
            Assert.True(id > 0);
            Assert.Equal(id, card.Id);
            Assert.NotNull(saved);
            Assert.Equal(customerId, saved.CustomerId);
            Assert.True(saved.IsActive);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Add And Get Check",
            [
                ("Generated card ID", id.ToString(), "CREATED OK"),
                ("Saved card found", (saved is not null).ToString(), "FOUND OK"),
                ("Customer ID", saved?.CustomerId.ToString() ?? "null", "MATCHED OK"),
                ("Active by default", saved?.IsActive.ToString() ?? "false", "ACTIVE OK")
            ]));
        });
    }

    // Adds an active card and a blocked card for a customer, then reads customer cards and all cards.
    // Customer has 2 cards (one active, one blocked), all belong to the customer; unknown customer 999 has none.
    [Fact]
    public async Task GetByCustomerId_ReturnsMultipleActiveAndBlockedCards()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Add one active card and one blocked card for the customer.
            await cards.AddAsync(new LoyaltyCard(customerId));
            await cards.AddAsync(new LoyaltyCard(customerId, false));

            // Load cards for the customer, all cards, and cards for non-existent customer 999.
            IReadOnlyList<LoyaltyCard> owned = await cards.GetByCustomerIdAsync(customerId);
            IReadOnlyList<LoyaltyCard> all = await cards.GetAllAsync();
            IReadOnlyList<LoyaltyCard> unknown = await cards.GetByCustomerIdAsync(999);

            // Check counts, active/blocked flags, ownership, and empty result for ID 999.
            Assert.Equal(2, owned.Count);
            Assert.Equal(2, all.Count);
            Assert.Contains(owned, card => card.IsActive);
            Assert.Contains(owned, card => !card.IsActive);
            Assert.All(owned, card => Assert.Equal(customerId, card.CustomerId));
            Assert.Empty(unknown);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Lookup By Customer Check",
            [
                ("Customer cards count", owned.Count.ToString(), "MATCHED OK"),
                ("Total cards count", all.Count.ToString(), "MATCHED OK"),
                ("Active / Blocked cards", $"{owned.Count(c => c.IsActive)} / {owned.Count(c => !c.IsActive)}", "VERIFIED OK"),
                ("Unknown customer 999", unknown.Count.ToString(), "EMPTY OK")
            ]));
        });
    }

    // Blocks a card, then activates it again; tries changing status for IDs 999 and 0.
    // Status toggles both ways, and missing IDs return false.
    [Fact]
    public async Task SetActiveStatus_BlocksAndReactivatesCard()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Add an active card and block it.
            LoyaltyCard card = new(customerId);
            await cards.AddAsync(card);

            bool blockedOk = await cards.SetActiveStatusAsync(card.Id, false);
            LoyaltyCard? blocked = await cards.GetByIdAsync(card.Id);

            // Reactivate the card and check missing IDs.
            bool reactivatedOk = await cards.SetActiveStatusAsync(card.Id, true);
            LoyaltyCard? reactivated = await cards.GetByIdAsync(card.Id);

            bool missing999 = await cards.SetActiveStatusAsync(999, false);
            bool missing0 = await cards.SetActiveStatusAsync(0, false);

            // Check block, reactivation, and false results for unknown IDs.
            Assert.True(blockedOk);
            Assert.NotNull(blocked);
            Assert.False(blocked.IsActive);

            Assert.True(reactivatedOk);
            Assert.NotNull(reactivated);
            Assert.True(reactivated.IsActive);

            Assert.False(missing999);
            Assert.False(missing0);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Block And Reactivate Check",
            [
                ("Block card", $"{blockedOk} (active={blocked.IsActive})", "BLOCKED OK"),
                ("Reactivate card", $"{reactivatedOk} (active={reactivated.IsActive})", "REACTIVATED OK"),
                ("Missing ID 999", missing999.ToString(), "FALSE OK"),
                ("Missing ID 0", missing0.ToString(), "FALSE OK")
            ]));
        });
    }

    // Queries cards by missing IDs and on an empty lookup.
    // GetById returns null, and list queries return empty collections.
    [Fact]
    public async Task MissingCard_ReturnsNullOrEmptyCollection()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Query non-existent card IDs and empty collections.
            LoyaltyCard? byId999 = await cards.GetByIdAsync(999);
            LoyaltyCard? byId0 = await cards.GetByIdAsync(0);
            IReadOnlyList<LoyaltyCard> all = await cards.GetAllAsync();
            IReadOnlyList<LoyaltyCard> byCustomer0 = await cards.GetByCustomerIdAsync(0);

            // Check null items and empty collections.
            Assert.Null(byId999);
            Assert.Null(byId0);
            Assert.Empty(all);
            Assert.Empty(byCustomer0);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Missing Queries Check",
            [
                ("GetById(999)", byId999 is null ? "null" : "found", "NULL OK"),
                ("GetById(0)", byId0 is null ? "null" : "found", "NULL OK"),
                ("GetAll count", all.Count.ToString(), "EMPTY OK"),
                ("GetByCustomerId(0)", byCustomer0.Count.ToString(), "EMPTY OK")
            ]));
        });
    }

    // Adds a card for a non-existent customer ID 999999.
    // Database rejects it on foreign key (SqliteException, code 19), and no card is saved.
    [Fact]
    public async Task InvalidCustomerForeignKey_IsRejected()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Attempt to insert a card with a missing customer foreign key.
            SqliteException exception =
                await Assert.ThrowsAsync<SqliteException>(
                    () => cards.AddAsync(new LoyaltyCard(999999)));

            IReadOnlyList<LoyaltyCard> all = await cards.GetAllAsync();

            // Check SQLite constraint error code 19 and empty cards table.
            Assert.Equal(19, exception.SqliteErrorCode);
            Assert.Empty(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Invalid Customer FK Check",
            [
                ("Exception type", exception.GetType().Name, "THROWN OK"),
                ("SQLite error code", exception.SqliteErrorCode.ToString(), "CODE 19 OK"),
                ("Saved cards count", all.Count.ToString(), "NONE SAVED OK")
            ]));
        });
    }

    // Adds a card inside a transaction and commits it.
    // After commit, the card is found in the database and belongs to the expected customer.
    [Fact]
    public async Task AddWithTransaction_CommitPersistsCard()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Open connection and start a transaction.
            await using SqliteConnection connection =
                factory.OpenConnection();

            await using SqliteTransaction transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync();

            // Add card within the transaction and commit.
            LoyaltyCard card = new(customerId);
            int id = await cards.AddAsync(card, transaction);
            await transaction.CommitAsync();

            // Read saved card after commit.
            LoyaltyCard? saved = await cards.GetByIdAsync(id);

            // Check card exists and has the right customer ID.
            Assert.NotNull(saved);
            Assert.Equal(customerId, saved.CustomerId);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Transaction Commit Check",
            [
                ("Card ID", id.ToString(), "COMMITTED OK"),
                ("Saved card found", (saved is not null).ToString(), "PERSISTED OK"),
                ("Customer ID", saved?.CustomerId.ToString() ?? "null", "MATCHED OK")
            ]));
        });
    }

    // Adds a card inside a transaction and rolls it back.
    // After rollback, the card is not in the database.
    [Fact]
    public async Task AddWithTransaction_RollbackRemovesCard()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Open connection and start a transaction.
            await using SqliteConnection connection =
                factory.OpenConnection();

            await using SqliteTransaction transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync();

            // Add card within the transaction and roll back.
            int id = await cards.AddAsync(
                new LoyaltyCard(customerId), transaction);

            await transaction.RollbackAsync();

            // Check card is no longer present.
            LoyaltyCard? saved = await cards.GetByIdAsync(id);
            Assert.Null(saved);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Transaction Rollback Check",
            [
                ("Card ID before rollback", id.ToString(), "ROLLED BACK OK"),
                ("Card after rollback", saved is null ? "null" : "found", "REMOVED OK")
            ]));
        });
    }

    // Registers a new customer and their card in one transaction, then rolls it back.
    // Both IDs are issued first, but after rollback neither customer nor card exists.
    [Fact]
    public async Task CustomerRegistrationRollback_RemovesCustomerAndCard()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Open connection and start a transaction.
            await using SqliteConnection connection =
                factory.OpenConnection();

            await using SqliteTransaction transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync();

            // Add a temporary customer and a card for that customer.
            Customer customer = new(categoryId, "Temporary Customer");
            int newCustomerId =
                await customers.AddAsync(customer, transaction);

            LoyaltyCard card = new(newCustomerId);
            int cardId = await cards.AddAsync(card, transaction);

            // Check both IDs were generated before rollback.
            Assert.True(newCustomerId > 0);
            Assert.True(cardId > 0);

            // Roll back the whole transaction.
            await transaction.RollbackAsync();

            // Check neither customer nor card exists after rollback.
            Customer? savedCustomer = await customers.GetByIdAsync(newCustomerId);
            LoyaltyCard? savedCard = await cards.GetByIdAsync(cardId);

            Assert.Null(savedCustomer);
            Assert.Null(savedCard);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Registration Rollback Check",
            [
                ("Issued customer / card IDs", $"{newCustomerId} / {cardId}", "ISSUED OK"),
                ("Customer after rollback", savedCustomer is null ? "null" : "found", "REMOVED OK"),
                ("Card after rollback", savedCard is null ? "null" : "found", "REMOVED OK")
            ]));
        });
    }

    // Passes an unrelated object instead of a SQLite transaction to AddAsync.
    // Throws ArgumentException with a resource message, and no card is created.
    [Fact]
    public async Task InvalidExternalTransaction_IsRejected()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Call AddAsync with an invalid external transaction object.
            LoyaltyCard card = new(customerId);
            ArgumentException exception =
                await Assert.ThrowsAsync<ArgumentException>(
                    () => cards.AddAsync(card, new object()));

            IReadOnlyList<LoyaltyCard> all = await cards.GetAllAsync();

            // Check exception type, localized resource message, and empty table.
            Assert.Contains(
                CoreResources.PurchaseExternalTransactionInvalid,
                exception.Message);
            Assert.Empty(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Invalid External Transaction Check",
            [
                ("Exception type", exception.GetType().Name, "THROWN OK"),
                ("Resource message match", "True", "VERIFIED OK"),
                ("Saved cards count", all.Count.ToString(), "NONE SAVED OK")
            ]));
        });
    }

    // Creates an isolated SQLite database with required schemas, one customer, and deletes it after the test.
    private static async Task WithDatabaseAsync(
        Func<CardRepository, CustomerRepository,
            SqliteConnectionFactory, int, int, Task> test)
    {
        // Build unique temporary database path.
        string databasePath = Path.Combine(
            Path.GetTempPath(),
            $"coffeeloyalty_card_{Guid.NewGuid():N}.db");

        try
        {
            SqliteConnectionFactory factory = new(databasePath);
            int categoryId;

            await using (SqliteConnection connection =
                factory.OpenConnection())
            {
                // Execute embedded SQL schemas in foreign-key order.
                string[] schemas =
                [
                    "CategoriesSchema.sql",
                    "CustomersSchema.sql",
                    "CardsSchema.sql"
                ];

                foreach (string schemaName in schemas)
                {
                    await using Stream schemaStream =
                        typeof(DatabaseInitializer).Assembly
                            .GetManifestResourceStream(
                                $"CoffeeLoyalty.Core.data.schemas.{schemaName}")
                        ?? throw new InvalidOperationException();

                    using StreamReader reader = new(schemaStream);

                    await using SqliteCommand command =
                        connection.CreateCommand();

                    command.CommandText = await reader.ReadToEndAsync();
                    await command.ExecuteNonQueryAsync();
                }

                // Insert a test category and get its ID.
                await using SqliteCommand seedCommand =
                    connection.CreateCommand();

                seedCommand.CommandText = """
                    INSERT INTO CATEGORIES (
                        categoryName, bonusAccrualRate, upgradeThreshold
                    )
                    VALUES ('Test', 0, 0);

                    SELECT last_insert_rowid();
                    """;

                categoryId = Convert.ToInt32(
                    await seedCommand.ExecuteScalarAsync());
            }

            // Create a test customer and initialize CardRepository.
            CustomerRepository customers = new(factory);

            int customerId = await customers.AddAsync(
                new Customer(categoryId, "Test Customer"));

            CardRepository cards = new(factory);

            // Run the test body.
            await test(cards, customers, factory, categoryId, customerId);
        }
        finally
        {
            // Clear SQLite connection pool and delete temporary database file.
            TestDatabasePool.Clear(databasePath);

            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }
}