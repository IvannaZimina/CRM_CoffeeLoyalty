// Overview of what is checked in this file:
// 1. Adding a category and reading it back by ID and list.
// 2. Updating an existing category and persisting changes.
// 3. Rejecting duplicate category names.
// 4. Handling missing category IDs on read and update.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CategoryRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for CategoryRepository on the real CATEGORIES SQLite schema.
public class CategoryRepositoryTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // Adds category "Test Silver" and reads it back by ID and as a list.
    // ID is generated and set on the object, all fields are saved, and the table has one row.
    [Fact]
    public async Task AddAndGetCategory_ReturnsSavedValues()
    {
        await WithDatabaseAsync(async repository =>
        {
            // Create and save category "Test Silver".
            CustomerCategory category = new("Test Silver", 0m, 50);
            int id = await repository.AddAsync(category);
            CustomerCategory? saved = await repository.GetByIdAsync(id);
            IReadOnlyList<CustomerCategory> all = await repository.GetAllAsync();

            // Check generated ID, saved fields, and single row in table.
            Assert.True(id > 0);
            Assert.Equal(id, category.Id);
            Assert.NotNull(saved);
            Assert.Equal("Test Silver", saved.CategoryName);
            Assert.Equal(50, saved.UpgradeThreshold);
            Assert.Equal(0m, saved.BonusAccrualRate);
            Assert.Single(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Category Add And Get Check",
            [
                ("Generated ID", id.ToString(), "CREATED OK"),
                ("Name / Threshold", $"{saved.CategoryName} / {saved.UpgradeThreshold}", "MATCHED OK"),
                ("Bonus accrual rate", saved.BonusAccrualRate.ToString(), "MATCHED OK"),
                ("Rows in table", all.Count.ToString(), "SINGLE ROW OK")
            ]));
        });
    }

    // Creates a category, changes name, threshold, and rate, saves changes, and re-reads the row.
    // Update returns true, and new values (Updated / 100 / 2) are saved in the database.
    [Fact]
    public async Task UpdateCategory_PersistsChanges()
    {
        await WithDatabaseAsync(async repository =>
        {
            // Create initial category and save it.
            CustomerCategory category = new("Original", 0m, 0);
            await repository.AddAsync(category);

            // Change name, threshold, and rate, then save changes.
            category.CategoryName = "Updated";
            category.UpgradeThreshold = 100;
            category.BonusAccrualRate = 2m;
            bool updated = await repository.UpdateAsync(category);

            // Re-read the row from the database.
            CustomerCategory? saved = await repository.GetByIdAsync(category.Id);

            // Check Update returns true and new values are saved.
            Assert.True(updated);
            Assert.NotNull(saved);
            Assert.Equal("Updated", saved.CategoryName);
            Assert.Equal(100, saved.UpgradeThreshold);
            Assert.Equal(2m, saved.BonusAccrualRate);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Category Update Check",
            [
                ("Update result", updated.ToString(), "UPDATED OK"),
                ("Name / Threshold", $"{saved.CategoryName} / {saved.UpgradeThreshold}", "PERSISTED OK"),
                ("Bonus accrual rate", saved.BonusAccrualRate.ToString(), "PERSISTED OK")
            ]));
        });
    }

    // Tries to add two categories with the same name.
    // Second insert is rejected with SqliteException (unique name), and one row stays in the table.
    [Fact]
    public async Task DuplicateCategoryName_IsRejected()
    {
        await WithDatabaseAsync(async repository =>
        {
            // Add first category with name "Unique".
            await repository.AddAsync(new CustomerCategory("Unique"));

            // Try to add a second category with the same name.
            SqliteException error = await Assert.ThrowsAsync<SqliteException>(
                () => repository.AddAsync(new CustomerCategory("Unique")));

            // Read all rows and check only one row remains.
            IReadOnlyList<CustomerCategory> all = await repository.GetAllAsync();
            Assert.Single(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Category Duplicate Name Check",
            [
                ("Duplicate rejected", error.GetType().Name, "REJECTED OK"),
                ("SQLite error code", error.SqliteErrorCode.ToString(), "UNIQUE OK"),
                ("Rows in table", all.Count.ToString(), "SINGLE ROW OK")
            ]));
        });
    }

    // Queries and updates a category with missing ID 999.
    // GetById returns null, and Update returns false.
    [Fact]
    public async Task MissingCategory_ReturnsNullOrFalse()
    {
        await WithDatabaseAsync(async repository =>
        {
            // Query missing ID 999 and try updating a category with ID 999.
            CustomerCategory? found = await repository.GetByIdAsync(999);
            CustomerCategory missing = new("Missing") { Id = 999 };
            bool updated = await repository.UpdateAsync(missing);

            // Check GetById returns null and Update returns false.
            Assert.Null(found);
            Assert.False(updated);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Category Missing ID Check",
            [
                ("GetById(999)", found is null ? "null" : "found", "NULL OK"),
                ("Update(999)", updated.ToString(), "FALSE OK")
            ]));
        });
    }

    // Creates an isolated SQLite database with the real category schema and deletes it after the test.
    private static async Task WithDatabaseAsync(
        Func<CategoryRepository, Task> test)
    {
        // Build unique temporary SQLite database path.
        string databasePath = Path.Combine(
            Path.GetTempPath(),
            $"coffeeloyalty_category_{Guid.NewGuid():N}.db");

        try
        {
            SqliteConnectionFactory factory = new(databasePath);

            await using (SqliteConnection connection =
                factory.OpenConnection())
            {
                // Load and run the embedded CATEGORIES schema.
                var assembly = typeof(DatabaseInitializer).Assembly;

                await using Stream schemaStream =
                    assembly.GetManifestResourceStream(
                        "CoffeeLoyalty.Core.data.schemas.CategoriesSchema.sql")
                    ?? throw new InvalidOperationException(
                        "Categories schema resource not found.");

                using StreamReader reader = new(schemaStream);
                string schema = await reader.ReadToEndAsync();

                await using SqliteCommand command =
                    connection.CreateCommand();

                command.CommandText = schema;
                await command.ExecuteNonQueryAsync();
            }

            // Create repository and run the test.
            CategoryRepository repository = new(factory);
            await test(repository);
        }
        finally
        {
            // Clear SQLite pool and delete temporary database file.
            TestDatabasePool.Clear(databasePath);

            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }
}