// Overview of what is checked in this file:
// 1. Adding a customer and reading back all saved fields.
// 2. Finding customer by card ID, including inactive cards, and handling missing cards.
// 3. Updating customer profile details, bonus balance, birth date, and active status.
// 4. Toggling active status only for existing customers.
// 5. Rejecting customers with a non-existent category foreign key.
// 6. Rolling back bonus balance updates inside a transaction.
// 7. Committing bonus balance updates inside a transaction.
// 8. Rolling back customer creation inside a transaction.
// 9. Rejecting invalid and completed external transactions.
// 10. Generating new IDs and preserving nullable birth dates and inactive status.
// 11. Rejecting invalid category changes without changing the saved customer.
// 12. Creating and updating a customer with a card in one shared transaction.
// 13. Returning null or false for missing and invalid identifiers.

// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CustomerRepositoryTests" --logger "console;verbosity=detailed"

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

// Integration tests for CustomerRepository on the CATEGORIES, CUSTOMERS, and CARDS schemas created by EF Core migrations.
public class CustomerRepositoryTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // CREATE AND READ (Customer data and generated ID)
    // ==========================================

    // Adds a customer with all fields (padded name, bonuses, birth date, registration timestamp) and reads it back.
    // All fields return intact, name is trimmed to "O'Brien", customer is active, and table has one row.
    [Fact]
    public async Task AddAndReadCustomer_RoundTripsFields()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Create customer with explicit timestamp, birth date, bonuses, and padded name.
            DateTime registered = new(2026, 11, 23, 12, 30, 0, DateTimeKind.Utc);
            Customer customer = new(
                categoryId,
                " O'Brien ",
                bonusBalance: 25,
                birthDate: new DateOnly(1996, 5, 20),
                timeStamp: registered);

            // Save customer and read it back by ID and as full list.
            int id = await repository.AddAsync(customer);
            Customer? saved = await repository.GetByIdAsync(id);
            IReadOnlyList<Customer> all = await repository.GetAllAsync();

            // Check generated ID, saved row, trimmed name, all fields, active flag, and row count.
            Assert.True(id > 0);
            Assert.Equal(id, customer.Id);
            Assert.NotNull(saved);
            Assert.Equal("O'Brien", saved.CustomerName);
            Assert.Equal(categoryId, saved.CategoryId);
            Assert.Equal(25, saved.BonusBalance);
            Assert.Equal(new DateOnly(1996, 5, 20), saved.BirthDate);
            Assert.Equal(registered, saved.TimeStamp);
            Assert.Equal(DateTimeKind.Utc, saved.TimeStamp.Kind);
            Assert.True(saved.IsActive);
            Assert.Single(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Add And Read Check",
            [
                ("Generated ID", id.ToString(), "CREATED OK"),
                ("Trimmed name", $"'{saved.CustomerName}'", "TRIMMED OK"),
                ("Category / Balance", $"{saved.CategoryId} / {saved.BonusBalance}", "MATCHED OK"),
                ("Birth / Registered", $"{saved.BirthDate:yyyy-MM-dd} / {saved.TimeStamp:O}", "ROUNDTRIP OK"),
                ("Active / Rows", $"{saved.IsActive} / {all.Count}", "VERIFIED OK"),
                ("Timestamp kind", saved.TimeStamp.Kind.ToString(), "UTC PRESERVED")
            ]));
        });
    }

    // ==========================================
    // CARD LOOKUP (LINQ join and inactive records)
    // ==========================================

    // Finds the owner even when both the customer and the loyalty card are inactive.
    [Fact]
    public async Task GetByCard_ReturnsOwnerForInactiveCard()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Save an inactive customer and create an inactive card using EF Core.
            Customer customer = new(categoryId, "Card Owner", isActive: false);
            await repository.AddAsync(customer);

            int cardId;
            await using (var context = factory.CreateDbContext())
            {
                LoyaltyCard card = new(customer.Id, isActive: false);
                context.Cards.Add(card);
                await context.SaveChangesAsync();
                cardId = card.Id;
            }

            // Look up owner by the inactive card ID and by missing card ID 999.
            Customer? owner = await repository.GetByCardAsync(cardId);
            Customer? unknownOwner = await repository.GetByCardAsync(999);

            // Check owner matches customer and unknown card returns null.
            Assert.NotNull(owner);
            Assert.Equal(customer.Id, owner.Id);
            Assert.False(owner.IsActive);
            Assert.Null(unknownOwner);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Lookup By Card Check",
            [
                ("Inactive card ID", cardId.ToString(), "INSERTED OK"),
                ("Owner ID by card", owner.Id.ToString(), "FOUND OK"),
                ("Owner active status", owner.IsActive.ToString(), "FALSE PRESERVED"),
                ("Unknown card 999", unknownOwner is null ? "null" : "found", "NULL OK")
            ]));
        });
    }

    // ==========================================
    // UPDATE (Profile, category, balance and timestamp)
    // ==========================================

    // Changes customer name, bonuses, birth date, and active status, saves and re-reads the record.
    // Update returns true, and all new values persist in the database.
    [Fact]
    public async Task UpdateCustomer_PersistsProfileAndBonusChanges()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Insert initial customer.
            Customer customer = new(categoryId, "Original", 10);
            await repository.AddAsync(customer);

            // Create a second category to verify foreign key changes.
            int newCategoryId;
            await using (var context = factory.CreateDbContext())
            {
                CustomerCategory category = new("Updated category");
                context.Categories.Add(category);
                await context.SaveChangesAsync();
                newCategoryId = category.Id;
            }

            // Update profile fields, category, bonus balance and active status.
            customer.CustomerName = "Updated";
            customer.CategoryId = newCategoryId;
            customer.BonusBalance = 75;
            customer.BirthDate = new DateOnly(2000, 1, 15);
            customer.IsActive = false;
            customer.TimeStamp = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

            bool updated = await repository.UpdateAsync(customer);
            bool unchangedUpdate = await repository.UpdateAsync(customer);
            Customer? saved = await repository.GetByIdAsync(customer.Id);

            // Check update succeeded and all updated values were saved.
            Assert.True(updated);
            Assert.True(unchangedUpdate);
            Assert.NotNull(saved);
            Assert.Equal("Updated", saved.CustomerName);
            Assert.Equal(newCategoryId, saved.CategoryId);
            Assert.Equal(customer.TimeStamp, saved.TimeStamp);
            Assert.Equal(DateTimeKind.Utc, saved.TimeStamp.Kind);
            Assert.Equal(75, saved.BonusBalance);
            Assert.Equal(new DateOnly(2000, 1, 15), saved.BirthDate);
            Assert.False(saved.IsActive);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Update Check",
            [
                ("Update result", updated.ToString(), "UPDATED OK"),
                ("Name / Balance", $"{saved.CustomerName} / {saved.BonusBalance}", "PERSISTED OK"),
                ("Birth date", saved.BirthDate?.ToString("yyyy-MM-dd") ?? "null", "PERSISTED OK"),
                ("Active status", saved.IsActive.ToString(), "INACTIVE OK"),
                ("Updated category ID", saved.CategoryId.ToString(), $"{newCategoryId} EXPECTED"),
                ("Updated timestamp", saved.TimeStamp.ToString("O"), "PERSISTED OK"),
                ("Unchanged update success", unchangedUpdate.ToString(), "TRUE EXPECTED")
            ]));
        });
    }

    // ==========================================
    // ACTIVE STATUS (Update only the account flag)
    // ==========================================

    // Blocks an existing customer and tries to block customer ID 999.
    // Existing customer returns true and becomes inactive; missing ID 999 returns false.
    [Fact]
    public async Task SetActiveStatus_UpdatesOnlyExistingCustomer()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Create active customer and block them.
            Customer customer = new(categoryId, "Active Customer", bonusBalance: 25);
            await repository.AddAsync(customer);

            bool blocked = await repository.SetActiveStatusAsync(customer.Id, false);
            bool blockedAgain = await repository.SetActiveStatusAsync(customer.Id, false);
            Customer? saved = await repository.GetByIdAsync(customer.Id);

            // Try blocking non-existent customer ID 999.
            bool missingResult = await repository.SetActiveStatusAsync(999, false);
            Customer? missing = await repository.GetByIdAsync(999);

            // Check existing customer became inactive and 999 returned false / null.
            Assert.True(blocked);
            Assert.NotNull(saved);
            Assert.False(saved.IsActive);
            Assert.True(blockedAgain);
            Assert.Equal(25, saved.BonusBalance);
            Assert.Equal(customer.CustomerName, saved.CustomerName);
            Assert.Equal(categoryId, saved.CategoryId);
            Assert.False(missingResult);
            Assert.Null(missing);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Set Active Status Check",
            [
                ("Block existing customer", $"{blocked} (active={saved.IsActive})", "BLOCKED OK"),
                ("Repeated block", blockedAgain.ToString(), "TRUE EXPECTED"),
                ("Bonus balance after block", saved.BonusBalance.ToString(), "25 PRESERVED"),
                ("Block missing ID 999", missingResult.ToString(), "FALSE OK"),
                ("Customer 999 lookup", missing is null ? "null" : "found", "NULL OK")
            ]));
        });
    }

    // ==========================================
    // FOREIGN KEY CONSTRAINTS (Valid customer categories)
    // ==========================================

    // Adds a customer with non-existent category 999999.
    // Database rejects the invalid foreign key (DbUpdateException wrapping SqliteException), and no customers remain in table.
    [Fact]
    public async Task InvalidCategoryForeignKey_IsRejected()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Attempt to insert customer with invalid category ID.
            Customer customer = new(999999, "Invalid Category");
            DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(
                () => repository.AddAsync(customer));

            SqliteException sqliteError = Assert.IsType<SqliteException>(exception.InnerException);

            IReadOnlyList<Customer> all = await repository.GetAllAsync();

            // Check SQLite constraint error code 19 and empty customers table.
            Assert.Equal(19, sqliteError.SqliteErrorCode);
            Assert.Equal(787, sqliteError.SqliteExtendedErrorCode);
            Assert.Empty(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Invalid Category FK Check",
            [
                ("Exception type", exception.GetType().Name, "THROWN OK"),
                ("SQLite error code", sqliteError.SqliteErrorCode.ToString(), "CODE 19 OK"),
                ("SQLite extended error", sqliteError.SqliteExtendedErrorCode.ToString(), "787, FOREIGN KEY OK"),
                ("Saved customers", all.Count.ToString(), "NONE SAVED OK")
            ]));
        });
    }

    // ==========================================
    // EXTERNAL TRANSACTIONS (Commit and rollback)
    // ==========================================

    // Changes customer bonuses inside a transaction and rolls it back.
    // UpdateAsync returns true inside transaction, but balance stays unchanged (12) after rollback.
    [Fact]
    public async Task UpdateWithTransaction_RollbackRestoresBonusBalance()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Insert customer with initial bonus balance 12.
            Customer customer = new(categoryId, "Rollback Customer", 12);
            await repository.AddAsync(customer);

            // Start transaction, update balance to 82, then roll back.
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            customer.BonusBalance = 82;
            bool updated = await repository.UpdateAsync(customer, transaction);
            Assert.Same(connection, transaction.Connection);
            await efTransaction.RollbackAsync();

            // Re-read customer from database.
            Customer? saved = await repository.GetByIdAsync(customer.Id);

            // Check update returned true in transaction and balance stayed 12 after rollback.
            Assert.True(updated);
            Assert.NotNull(saved);
            Assert.Equal(12, saved.BonusBalance);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Update Rollback Check",
            [
                ("Update in transaction", updated.ToString(), "APPLIED OK"),
                ("Balance after rollback", saved.BonusBalance.ToString(), "RESTORED 12 OK")
            ]));
        });
    }

    // Changes customer bonuses inside a transaction and commits it.
    // Balance is saved (95) after commit.
    [Fact]
    public async Task UpdateWithTransaction_CommitPersistsBonusBalance()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Insert customer with initial bonus balance 20.
            Customer customer = new(categoryId, "Commit Customer", 20);
            await repository.AddAsync(customer);

            // Start transaction, update balance to 95, and commit.
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            customer.BonusBalance = 95;
            bool updated = await repository.UpdateAsync(customer, transaction);
            Assert.Same(connection, transaction.Connection);
            await efTransaction.CommitAsync();

            // Re-read customer from database.
            Customer? saved = await repository.GetByIdAsync(customer.Id);

            // Check update returned true and balance is 95 after commit.
            Assert.True(updated);
            Assert.NotNull(saved);
            Assert.Equal(95, saved.BonusBalance);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Update Commit Check",
            [
                ("Update in transaction", updated.ToString(), "APPLIED OK"),
                ("Balance after commit", saved.BonusBalance.ToString(), "PERSISTED 95 OK")
            ]));
        });
    }

    // Adds a customer inside a transaction and rolls it back.
    // ID was issued, but customer does not exist in database after rollback.
    [Fact]
    public async Task AddWithTransaction_RollbackRemovesCustomer()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Start transaction and add temporary customer.
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            Customer customer = new(categoryId, "Temporary Customer");
            int id = await repository.AddAsync(customer, transaction);
            Assert.Same(connection, transaction.Connection);
            await efTransaction.RollbackAsync();

            // Check customer is not found after rollback.
            Customer? saved = await repository.GetByIdAsync(id);
            Assert.True(id > 0);
            Assert.Null(saved);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Add Rollback Check",
            [
                ("ID issued in transaction", id.ToString(), "ISSUED OK"),
                ("Customer after rollback", saved is null ? "null" : "found", "REMOVED OK")
            ]));
        });
    }

    // ==========================================
    // INVALID TRANSACTIONS (Preserve argument validation)
    // ==========================================

    // Passes a non-SQLite transaction object to UpdateAsync.
    // ArgumentException is thrown with PurchaseExternalTransactionInvalid from resources.
    [Fact]
    public async Task InvalidExternalTransaction_IsRejected()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Insert customer and call UpdateAsync with an invalid transaction object.
            Customer customer = new(categoryId, "Invalid Transaction");
            await repository.AddAsync(customer);

            ArgumentException exception = await Assert.ThrowsAsync<ArgumentException>(
                () => repository.UpdateAsync(customer, new object()));

            // A completed transaction must also be rejected.
            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            await efTransaction.RollbackAsync();

            ArgumentException completedError = await Assert.ThrowsAsync<ArgumentException>(
                () => repository.AddAsync(new Customer(categoryId, "Completed transaction"), transaction));

            Assert.Contains(CoreResources.PurchaseExternalTransactionInvalid, exception.Message);
            Assert.Contains(CoreResources.PurchaseExternalTransactionInvalid, completedError.Message);

            IReadOnlyList<Customer> all = await repository.GetAllAsync();
            Assert.Single(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Invalid External Transaction Check",
            [
                ("Exception type", exception.GetType().Name, "THROWN OK"),
                ("Resource message match", exception.Message.Contains(CoreResources.PurchaseExternalTransactionInvalid).ToString(), "VERIFIED OK"),
                ("Completed transaction error", completedError.GetType().Name, "ArgumentException"),
                ("Rows stored", all.Count.ToString(), "1 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // GENERATED IDS (Nullable fields and inactive status)
    // ==========================================

    [Fact]
    public async Task AddCustomer_GeneratesIdAndPreservesNullableAndInactiveValues()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            Customer first = new(categoryId, "Zebra", birthDate: null, isActive: false) { Id = 999 };
            Customer second = new(categoryId, "Alpha", bonusBalance: 10);

            int firstId = await repository.AddAsync(first);
            int secondId = await repository.AddAsync(second);

            IReadOnlyList<Customer> all = await repository.GetAllAsync();

            Assert.True(firstId > 0);
            Assert.NotEqual(999, firstId);
            Assert.Equal(firstId, first.Id);
            Assert.True(secondId > firstId);
            Assert.Equal(new[] { firstId, secondId }, all.Select(customer => customer.Id));
            Assert.Null(all[0].BirthDate);
            Assert.False(all[0].IsActive);
            Assert.Equal(DateTimeKind.Utc, all[0].TimeStamp.Kind);

            _output.WriteLine(TestReportTableBuilder.Build("Customer ID and optional fields check",
            [
                ("Supplied ID", "999", "IGNORED OK"),
                ("Generated ID", firstId.ToString(), "CREATED OK"),
                ("Returned IDs", string.Join(", ", all.Select(customer => customer.Id)), "ID ORDER OK"),
                ("Optional birth date", all[0].BirthDate?.ToString("yyyy-MM-dd") ?? "null", "NULL PRESERVED"),
                ("Inactive status", all[0].IsActive.ToString(), "FALSE PRESERVED"),
                ("Timestamp kind", all[0].TimeStamp.Kind.ToString(), "UTC PRESERVED")
            ]));
        });
    }

    // ==========================================
    // FAILED UPDATE (Preserve stored customer after invalid category)
    // ==========================================

    [Fact]
    public async Task UpdateCustomer_InvalidCategory_PreservesExistingRecord()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            Customer customer = new(categoryId, "Original", 25);
            await repository.AddAsync(customer);

            customer.CategoryId = 999999;
            customer.CustomerName = "Changed";
            customer.BonusBalance = 80;

            DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(
                () => repository.UpdateAsync(customer));

            SqliteException sqliteError = Assert.IsType<SqliteException>(error.InnerException);
            Assert.Equal(19, sqliteError.SqliteErrorCode);
            Assert.Equal(787, sqliteError.SqliteExtendedErrorCode);

            Customer? saved = await repository.GetByIdAsync(customer.Id);
            Assert.NotNull(saved);
            Assert.Equal(categoryId, saved.CategoryId);
            Assert.Equal("Original", saved.CustomerName);
            Assert.Equal(25, saved.BonusBalance);

            _output.WriteLine(TestReportTableBuilder.Build("Customer invalid category update check",
            [
                ("SQLite extended error", sqliteError.SqliteExtendedErrorCode.ToString(), "787, FOREIGN KEY"),
                ("Stored category ID", saved.CategoryId.ToString(), $"{categoryId} PRESERVED"),
                ("Customer name", saved.CustomerName, "Original preserved"),
                ("Bonus balance", saved.BonusBalance.ToString(), "25 PRESERVED")
            ]));
        });
    }

    // ==========================================
    // SHARED TRANSACTION (Customer and loyalty card)
    // ==========================================

    [Fact]
    public async Task AddAndUpdateCustomerWithCard_SharedTransaction_CommitsAllRecords()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            CardRepository cards = new(factory);

            await using var transactionContext = factory.CreateDbContext();
            await using var efTransaction = await transactionContext.Database.BeginTransactionAsync();
            var transaction = (SqliteTransaction)efTransaction.GetDbTransaction();
            var connection = (SqliteConnection)transactionContext.Database.GetDbConnection();

            Customer customer = new(categoryId, "New customer");
            int customerId = await repository.AddAsync(customer, transaction);

            // The new customer is not committed yet. Its card must use the same transaction.
            LoyaltyCard card = new(customerId);
            int cardId = await cards.AddAsync(card, transaction);

            // Updating the new customer must also use the uncommitted record.
            customer.BonusBalance = 30;
            bool updated = await repository.UpdateAsync(customer, transaction);

            Assert.True(updated);
            Assert.True(customerId > 0);
            Assert.True(cardId > 0);
            Assert.Same(connection, transaction.Connection);

            await efTransaction.CommitAsync();

            Customer? owner = await repository.GetByCardAsync(cardId);
            Assert.NotNull(owner);
            Assert.Equal(customerId, owner.Id);
            Assert.Equal(30, owner.BonusBalance);

            IReadOnlyList<Customer> all = await repository.GetAllAsync();
            Assert.Single(all);

            _output.WriteLine(TestReportTableBuilder.Build("Shared customer and card transaction check",
            [
                ("Generated customer ID", customerId.ToString(), "CREATED OK"),
                ("Generated card ID", cardId.ToString(), "CREATED OK"),
                ("Uncommitted customer update", updated.ToString(), "TRUE EXPECTED"),
                ("Owner ID after commit", owner.Id.ToString(), $"{customerId} EXPECTED"),
                ("Bonus balance after commit", owner.BonusBalance.ToString(), "30 EXPECTED"),
                ("Customers after commit", all.Count.ToString(), "1 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // MISSING IDENTIFIERS (Null and false results)
    // ==========================================

    [Fact]
    public async Task MissingCustomer_ReturnsNullOrFalse()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            Customer? missing = await repository.GetByIdAsync(999);
            Customer? invalid = await repository.GetByIdAsync(0);
            Customer? invalidCard = await repository.GetByCardAsync(0);

            bool updatedMissing = await repository.UpdateAsync(new Customer(categoryId, "Missing") { Id = 999 });
            bool updatedInvalid = await repository.UpdateAsync(new Customer(categoryId, "Invalid") { Id = 0 });
            bool blockedInvalid = await repository.SetActiveStatusAsync(0, false);

            Assert.Null(missing);
            Assert.Null(invalid);
            Assert.Null(invalidCard);
            Assert.False(updatedMissing);
            Assert.False(updatedInvalid);
            Assert.False(blockedInvalid);

            _output.WriteLine(TestReportTableBuilder.Build("Customer missing identifier check",
            [
                ("GetById(999)", missing is null ? "null" : "found", "NULL EXPECTED"),
                ("GetById(0)", invalid is null ? "null" : "found", "NULL EXPECTED"),
                ("GetByCard(0)", invalidCard is null ? "null" : "found", "NULL EXPECTED"),
                ("Update(999)", updatedMissing.ToString(), "FALSE EXPECTED"),
                ("Update(0)", updatedInvalid.ToString(), "FALSE EXPECTED"),
                ("SetActiveStatus(0)", blockedInvalid.ToString(), "FALSE EXPECTED")
            ]));
        });
    }

    // ==========================================
    // TEST DATABASE (EF Core migrations and test category)
    // ==========================================

    private static async Task WithDatabaseAsync(
        Func<CustomerRepository, CoffeeLoyaltyDbContextFactory, int, Task> test)
    {
        using var database = new EfTestDatabase();

        int categoryId;
        await using (var context = database.Factory.CreateDbContext())
        {
            // Apply the actual migrations; add only the category required by these tests.
            await context.Database.MigrateAsync();

            CustomerCategory category = new("Test");
            context.Categories.Add(category);
            await context.SaveChangesAsync();
            categoryId = category.Id;
        }

        // Reuse the EF Core factory for caller-owned transactions.
        CoffeeLoyaltyDbContextFactory factory = database.Factory;
        CustomerRepository repository = new(database.Factory);

        await test(repository, factory, categoryId);
    }
}
