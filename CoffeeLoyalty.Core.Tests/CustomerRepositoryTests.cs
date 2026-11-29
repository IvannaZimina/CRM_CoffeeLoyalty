// Overview of what is checked in this file:
// 1. Adding a customer and reading back all saved fields.
// 2. Finding customer by card ID, including inactive cards, and handling missing cards.
// 3. Updating customer profile details, bonus balance, birth date, and active status.
// 4. Toggling active status only for existing customers.
// 5. Rejecting customers with a non-existent category foreign key.
// 6. Rolling back bonus balance updates inside a transaction.
// 7. Committing bonus balance updates inside a transaction.
// 8. Rolling back customer creation inside a transaction.
// 9. Rejecting non-SQLite external transactions.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CustomerRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using CoffeeLoyalty.Core.resources;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for CustomerRepository on real CATEGORIES, CUSTOMERS, and CARDS schemas.
public class CustomerRepositoryTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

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
            Assert.True(saved.IsActive);
            Assert.Single(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Add And Read Check",
            [
                ("Generated ID", id.ToString(), "CREATED OK"),
                ("Trimmed name", $"'{saved.CustomerName}'", "TRIMMED OK"),
                ("Category / Balance", $"{saved.CategoryId} / {saved.BonusBalance}", "MATCHED OK"),
                ("Birth / Registered", $"{saved.BirthDate:yyyy-MM-dd} / {saved.TimeStamp:O}", "ROUNDTRIP OK"),
                ("Active / Rows", $"{saved.IsActive} / {all.Count}", "VERIFIED OK")
            ]));
        });
    }

    // Adds a customer, manually inserts an inactive card, and looks up the owner by card ID.
    // Owner is found even for an inactive card; unknown card 999 returns null.
    [Fact]
    public async Task GetByCard_ReturnsOwnerForInactiveCard()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Save a customer first.
            Customer customer = new(categoryId, "Card Owner");
            await repository.AddAsync(customer);

            // Manually insert an inactive card linked to this customer.
            await using SqliteConnection connection = factory.OpenConnection();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO CARDS (customerID, isActive)
                VALUES (@customerId, 0);
                SELECT last_insert_rowid();
                """;
            command.Parameters.Add("@customerId", SqliteType.Integer).Value = customer.Id;
            int cardId = Convert.ToInt32(await command.ExecuteScalarAsync());

            // Look up owner by the inactive card ID and by missing card ID 999.
            Customer? owner = await repository.GetByCardAsync(cardId);
            Customer? unknownOwner = await repository.GetByCardAsync(999);

            // Check owner matches customer and unknown card returns null.
            Assert.NotNull(owner);
            Assert.Equal(customer.Id, owner.Id);
            Assert.Null(unknownOwner);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Lookup By Card Check",
            [
                ("Inactive card ID", cardId.ToString(), "INSERTED OK"),
                ("Owner ID by card", owner.Id.ToString(), "FOUND OK"),
                ("Unknown card 999", unknownOwner is null ? "null" : "found", "NULL OK")
            ]));
        });
    }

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

            // Update profile fields, bonus balance, and active status.
            customer.CustomerName = "Updated";
            customer.BonusBalance = 75;
            customer.BirthDate = new DateOnly(2000, 1, 15);
            customer.IsActive = false;

            bool updated = await repository.UpdateAsync(customer);
            Customer? saved = await repository.GetByIdAsync(customer.Id);

            // Check update succeeded and all updated values were saved.
            Assert.True(updated);
            Assert.NotNull(saved);
            Assert.Equal("Updated", saved.CustomerName);
            Assert.Equal(75, saved.BonusBalance);
            Assert.Equal(new DateOnly(2000, 1, 15), saved.BirthDate);
            Assert.False(saved.IsActive);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Update Check",
            [
                ("Update result", updated.ToString(), "UPDATED OK"),
                ("Name / Balance", $"{saved.CustomerName} / {saved.BonusBalance}", "PERSISTED OK"),
                ("Birth date", saved.BirthDate?.ToString("yyyy-MM-dd") ?? "null", "PERSISTED OK"),
                ("Active status", saved.IsActive.ToString(), "INACTIVE OK")
            ]));
        });
    }

    // Blocks an existing customer and tries to block customer ID 999.
    // Existing customer returns true and becomes inactive; missing ID 999 returns false.
    [Fact]
    public async Task SetActiveStatus_UpdatesOnlyExistingCustomer()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Create active customer and block them.
            Customer customer = new(categoryId, "Active Customer");
            await repository.AddAsync(customer);

            bool blocked = await repository.SetActiveStatusAsync(customer.Id, false);
            Customer? saved = await repository.GetByIdAsync(customer.Id);

            // Try blocking non-existent customer ID 999.
            bool missingResult = await repository.SetActiveStatusAsync(999, false);
            Customer? missing = await repository.GetByIdAsync(999);

            // Check existing customer became inactive and 999 returned false / null.
            Assert.True(blocked);
            Assert.NotNull(saved);
            Assert.False(saved.IsActive);
            Assert.False(missingResult);
            Assert.Null(missing);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Set Active Status Check",
            [
                ("Block existing customer", $"{blocked} (active={saved.IsActive})", "BLOCKED OK"),
                ("Block missing ID 999", missingResult.ToString(), "FALSE OK"),
                ("Customer 999 lookup", missing is null ? "null" : "found", "NULL OK")
            ]));
        });
    }

    // Adds a customer with non-existent category 999999.
    // Database rejects on foreign key (SqliteException, code 19), and no customers remain in table.
    [Fact]
    public async Task InvalidCategoryForeignKey_IsRejected()
    {
        await WithDatabaseAsync(async (repository, factory, categoryId) =>
        {
            // Attempt to insert customer with invalid category ID.
            Customer customer = new(999999, "Invalid Category");
            SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
                () => repository.AddAsync(customer));

            IReadOnlyList<Customer> all = await repository.GetAllAsync();

            // Check SQLite constraint error code 19 and empty customers table.
            Assert.Equal(19, exception.SqliteErrorCode);
            Assert.Empty(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Invalid Category FK Check",
            [
                ("Exception type", exception.GetType().Name, "THROWN OK"),
                ("SQLite error code", exception.SqliteErrorCode.ToString(), "CODE 19 OK"),
                ("Saved customers", all.Count.ToString(), "NONE SAVED OK")
            ]));
        });
    }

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
            await using SqliteConnection connection = factory.OpenConnection();
            await using SqliteTransaction transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync();

            customer.BonusBalance = 82;
            bool updated = await repository.UpdateAsync(customer, transaction);
            await transaction.RollbackAsync();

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
            await using SqliteConnection connection = factory.OpenConnection();
            await using SqliteTransaction transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync();

            customer.BonusBalance = 95;
            bool updated = await repository.UpdateAsync(customer, transaction);
            await transaction.CommitAsync();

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
            await using SqliteConnection connection = factory.OpenConnection();
            await using SqliteTransaction transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync();

            Customer customer = new(categoryId, "Temporary Customer");
            int id = await repository.AddAsync(customer, transaction);
            await transaction.RollbackAsync();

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

            // Check exception message contains expected resource text.
            Assert.Contains(
                CoreResources.PurchaseExternalTransactionInvalid,
                exception.Message);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Customer Invalid External Transaction Check",
            [
                ("Exception type", exception.GetType().Name, "THROWN OK"),
                ("Resource message match", "True", "VERIFIED OK")
            ]));
        });
    }

    // Creates an isolated database using the real category, customer, and card schemas and deletes it after the test.
    private static async Task WithDatabaseAsync(
        Func<CustomerRepository, SqliteConnectionFactory, int, Task> test)
    {
        // Build unique temporary SQLite database path.
        string databasePath = Path.Combine(
            Path.GetTempPath(),
            $"coffeeloyalty_customer_{Guid.NewGuid():N}.db");

        try
        {
            SqliteConnectionFactory factory = new(databasePath);
            int categoryId;

            await using (SqliteConnection connection =
                factory.OpenConnection())
            {
                // Execute embedded SQL schemas in dependency order.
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

                // Seed a test category and read its generated ID.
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

            // Create repository and execute test callback.
            CustomerRepository repository = new(factory);
            await test(repository, factory, categoryId);
        }
        finally
        {
            // Release connection pool and delete temporary database file.
            TestDatabasePool.Clear(databasePath);

            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }
}