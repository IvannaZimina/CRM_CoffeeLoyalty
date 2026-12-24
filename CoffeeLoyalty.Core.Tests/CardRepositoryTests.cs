// Overview of what is checked in this file:
// 1. Adds a card and reads it by ID; checks generated ID, saved row, CustomerId, and default active status.
// 2. Adds an active and a blocked card; checks customer cards, all cards, active/blocked flags, ownership, and unknown customer 999.
// 3. Blocks and reactivates a card; checks status changes and false results for missing IDs 999 and 0.
// 4. Queries missing IDs and empty collections; checks null results and empty lists.
// 5. Adds a card for missing customer 999999; checks SQLite foreign key error 19 and empty cards table.
// 6. Adds a card in a transaction and commits; checks card is saved and linked to customer.
// 7. Adds a card in a transaction and rolls back; checks card is not saved.
// 8. Adds a customer and card in one transaction and rolls back; checks neither is saved.
// 9. Rejects invalid or completed external transactions without inserting cards.
// 10. Generates a new ID and filters cards by customer in ID order.
// 11. Commits a new customer and card in the same external transaction.
// 12. Rejects an invalid card foreign key and rolls back the pending customer.

// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CardRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for CardRepository on the CATEGORIES, CUSTOMERS, and CARDS schemas created by EF Core migrations.
public class CardRepositoryTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // CREATE AND READ (Card data and generated ID)
    // ==========================================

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

    // ==========================================
    // CARD LISTING (Active and blocked cards per customer)
    // ==========================================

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

    // ==========================================
    // ACTIVE STATUS (Block and reactivate)
    // ==========================================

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
            bool blockedAgain = await cards.SetActiveStatusAsync(card.Id, false);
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
            Assert.True(blockedAgain);
            Assert.Equal(customerId, blocked.CustomerId);

            Assert.True(reactivatedOk);
            Assert.NotNull(reactivated);
            Assert.True(reactivated.IsActive);
            Assert.Equal(customerId, reactivated.CustomerId);
            Assert.Equal(card.Id, reactivated.Id);

            Assert.False(missing999);
            Assert.False(missing0);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Block And Reactivate Check",
            [
                ("Block card", $"{blockedOk} (active={blocked.IsActive})", "BLOCKED OK"),
                ("Reactivate card", $"{reactivatedOk} (active={reactivated.IsActive})", "REACTIVATED OK"),
                ("Repeated block", blockedAgain.ToString(), "TRUE EXPECTED"),
                ("Customer ID after reactivation", reactivated.CustomerId.ToString(), $"{customerId} PRESERVED"),
                ("Missing ID 999", missing999.ToString(), "FALSE OK"),
                ("Missing ID 0", missing0.ToString(), "FALSE OK")
            ]));
        });
    }

    // ==========================================
    // MISSING IDENTIFIERS (Null and empty collections)
    // ==========================================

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

    // ==========================================
    // FOREIGN KEY CONSTRAINTS (Valid card ownership)
    // ==========================================

    // Adds a card for a non-existent customer ID 999999.
    // Database rejects it with DbUpdateException wrapping the SQLite foreign key error, and no card is saved.
    [Fact]
    public async Task InvalidCustomerForeignKey_IsRejected()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Attempt to insert a card with a missing customer foreign key.
            DbUpdateException exception =
                await Assert.ThrowsAsync<DbUpdateException>(
                    () => cards.AddAsync(new LoyaltyCard(999999)));

            SqliteException sqliteError = Assert.IsType<SqliteException>(exception.InnerException);

            IReadOnlyList<LoyaltyCard> all = await cards.GetAllAsync();

            // Check SQLite constraint error code 19 and empty cards table.
            Assert.Equal(19, sqliteError.SqliteErrorCode);
            Assert.Equal(787, sqliteError.SqliteExtendedErrorCode);
            Assert.Empty(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Card Invalid Customer FK Check",
            [
                ("Exception type", exception.GetType().Name, "THROWN OK"),
                ("SQLite error code", sqliteError.SqliteErrorCode.ToString(), "CODE 19 OK"),
                ("SQLite extended error", sqliteError.SqliteExtendedErrorCode.ToString(), "787, FOREIGN KEY OK"),
                ("Saved cards count", all.Count.ToString(), "NONE SAVED OK")
            ]));
        });
    }

    // ==========================================
    // EXTERNAL TRANSACTIONS (Commit and rollback)
    // ==========================================

    // Adds a card inside a transaction and commits it.
    // After commit, the card is found in the database and belongs to the expected customer.
    [Fact]
    public async Task AddWithTransaction_CommitPersistsCard()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            // Open connection and start a transaction.
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            // Add card within the transaction and commit.
            LoyaltyCard card = new(customerId);
            int id = await cards.AddAsync(card, transaction);
            Assert.Same(connection, transaction.Connection);
            await efTransaction.CommitAsync();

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
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            // Add card within the transaction and roll back.
            int id = await cards.AddAsync(
                new LoyaltyCard(customerId), transaction);

            Assert.Same(connection, transaction.Connection);
            await efTransaction.RollbackAsync();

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
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            // Add a temporary customer and a card for that customer.
            Customer customer = new(categoryId, "Temporary Customer");
            int newCustomerId =
                await customers.AddAsync(customer, transaction);

            LoyaltyCard card = new(newCustomerId);
            int cardId = await cards.AddAsync(card, transaction);

            // Check both IDs were generated before rollback.
            Assert.True(newCustomerId > 0);
            Assert.True(cardId > 0);
            Assert.Same(connection, transaction.Connection);

            // Roll back the whole transaction.
            await efTransaction.RollbackAsync();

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

    // ==========================================
    // INVALID TRANSACTIONS (Argument validation)
    // ==========================================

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

            // Reject a transaction that has already been completed.
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            await efTransaction.RollbackAsync();

            ArgumentException completedError = await Assert.ThrowsAsync<ArgumentException>(
                () => cards.AddAsync(new LoyaltyCard(customerId), transaction));

            Assert.Contains(CoreResources.PurchaseExternalTransactionInvalid, completedError.Message);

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
                ("Resource message match", exception.Message.Contains(CoreResources.PurchaseExternalTransactionInvalid).ToString(), "VERIFIED OK"),
                ("Completed transaction error", completedError.GetType().Name, "ArgumentException EXPECTED"),
                ("Saved cards count", all.Count.ToString(), "NONE SAVED OK")
            ]));
        });
    }

    // ==========================================
    // GENERATED IDS AND OWNERSHIP (Customer-specific card lists)
    // ==========================================

    [Fact]
    public async Task AddCard_GeneratesIdAndFiltersCardsByCustomerInIdOrder()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            Customer otherOwner = new(categoryId, "Other customer");
            await customers.AddAsync(otherOwner);

            LoyaltyCard first = new(customerId, false) { Id = 999 };
            LoyaltyCard other = new(otherOwner.Id);
            LoyaltyCard last = new(customerId);

            int firstId = await cards.AddAsync(first);
            int otherId = await cards.AddAsync(other);
            int lastId = await cards.AddAsync(last);

            IReadOnlyList<LoyaltyCard> all = await cards.GetAllAsync();
            IReadOnlyList<LoyaltyCard> owned = await cards.GetByCustomerIdAsync(customerId);

            Assert.True(firstId > 0);
            Assert.NotEqual(999, firstId);
            Assert.Equal(firstId, first.Id);
            Assert.True(otherId > firstId);
            Assert.True(lastId > otherId);
            Assert.Equal(new[] { firstId, otherId, lastId }, all.Select(card => card.Id));
            Assert.Equal(new[] { firstId, lastId }, owned.Select(card => card.Id));
            Assert.All(owned, card => Assert.Equal(customerId, card.CustomerId));
            Assert.False(owned[0].IsActive);
            Assert.True(owned[1].IsActive);

            _output.WriteLine(TestReportTableBuilder.Build("Card generated ID and ownership check",
            [
                ("Supplied ID", "999", "IGNORED OK"),
                ("Generated first ID", firstId.ToString(), "CREATED OK"),
                ("All card IDs", string.Join(", ", all.Select(card => card.Id)), "ID ORDER OK"),
                ("Owner card IDs", string.Join(", ", owned.Select(card => card.Id)), "ONLY OWNER CARDS"),
                ("Other owner's card ID", otherId.ToString(), "EXCLUDED"),
                ("First card active status", owned[0].IsActive.ToString(), "FALSE PRESERVED")
            ]));
        });
    }

    // ==========================================
    // REGISTRATION COMMIT (Customer and card in one transaction)
    // ==========================================

    [Fact]
    public async Task CustomerRegistrationCommit_PersistsCustomerAndCard()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            Customer customer = new(categoryId, "New customer");
            int newCustomerId = await customers.AddAsync(customer, transaction);

            // Both EF Core repositories must see the same uncommitted customer.
            // Regular registration must ignore a supplied card ID even in a transaction.
            LoyaltyCard card = new(newCustomerId) { Id = 999 };
            int cardId = await cards.AddAsync(card, transaction);

            Assert.True(newCustomerId > 0);
            Assert.True(cardId > 0);
            Assert.NotEqual(999, cardId);
            Assert.Equal(cardId, card.Id);
            Assert.Same(connection, transaction.Connection);

            await efTransaction.CommitAsync();

            Customer? savedCustomer = await customers.GetByIdAsync(newCustomerId);
            LoyaltyCard? savedCard = await cards.GetByIdAsync(cardId);
            Customer? owner = await customers.GetByCardAsync(cardId);

            Assert.NotNull(savedCustomer);
            Assert.NotNull(savedCard);
            Assert.NotNull(owner);
            Assert.Equal(newCustomerId, savedCard.CustomerId);
            Assert.Equal(newCustomerId, owner.Id);

            _output.WriteLine(TestReportTableBuilder.Build("Customer and card registration commit check",
            [
                ("New customer ID", savedCustomer.Id.ToString(), "COMMITTED OK"),
                ("New card ID", savedCard.Id.ToString(), "COMMITTED OK"),
                ("Stored customer FK", savedCard.CustomerId.ToString(), $"{newCustomerId} EXPECTED"),
                ("Customer found by card", owner.Id.ToString(), $"{newCustomerId} EXPECTED")
            ]));
        });
    }

    // ==========================================
    // REGISTRATION FAILURE (Rollback after foreign key violation)
    // ==========================================

    [Fact]
    public async Task CustomerRegistration_InvalidCard_RollbackRemovesCustomer()
    {
        await WithDatabaseAsync(async (cards, customers, factory, categoryId, customerId) =>
        {
            int beforeCustomers = (await customers.GetAllAsync()).Count;
            int beforeCards = (await cards.GetAllAsync()).Count;

            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            Customer customer = new(categoryId, "Pending customer");
            int newCustomerId = await customers.AddAsync(customer, transaction);

            DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(
                () => cards.AddAsync(new LoyaltyCard(999999), transaction));

            SqliteException sqliteError = Assert.IsType<SqliteException>(error.InnerException);
            Assert.Equal(19, sqliteError.SqliteErrorCode);
            Assert.Equal(787, sqliteError.SqliteExtendedErrorCode);

            // The caller still owns the transaction after EF reports a failed insert.
            Assert.Same(connection, transaction.Connection);
            await efTransaction.RollbackAsync();

            Customer? pending = await customers.GetByIdAsync(newCustomerId);
            int afterCustomers = (await customers.GetAllAsync()).Count;
            int afterCards = (await cards.GetAllAsync()).Count;

            Assert.Null(pending);
            Assert.Equal(beforeCustomers, afterCustomers);
            Assert.Equal(beforeCards, afterCards);

            _output.WriteLine(TestReportTableBuilder.Build("Registration rollback after card FK violation",
            [
                ("Issued customer ID", newCustomerId.ToString(), "ISSUED OK"),
                ("SQLite extended error", sqliteError.SqliteExtendedErrorCode.ToString(), "787, FOREIGN KEY"),
                ("Customer after rollback", pending is null ? "null" : "found", "REMOVED OK"),
                ("Customer count before / after", $"{beforeCustomers} / {afterCustomers}", "UNCHANGED"),
                ("Card count before / after", $"{beforeCards} / {afterCards}", "UNCHANGED")
            ]));
        });
    }

    // ==========================================
    // TEST DATABASE (EF Core migrations and required test data)
    // ==========================================

    private static async Task WithDatabaseAsync(
        Func<CardRepository, CustomerRepository,
            CoffeeLoyaltyDbContextFactory, int, int, Task> test)
    {
        using var database = new EfTestDatabase();

        int categoryId;

        await using (var context = database.Factory.CreateDbContext())
        {
            // Apply migrations without inserting demo records.
            await context.Database.MigrateAsync();

            CustomerCategory category = new("Test");
            context.Categories.Add(category);
            await context.SaveChangesAsync();
            categoryId = category.Id;
        }

        CustomerRepository customers = new(database.Factory);
        int customerId = await customers.AddAsync(new Customer(categoryId, "Test Customer"));
        CardRepository cards = new(database.Factory);

        // Reuse the EF Core factory for caller-owned transactions.
        CoffeeLoyaltyDbContextFactory factory = database.Factory;

        await test(cards, customers, factory, categoryId, customerId);
    }
}
