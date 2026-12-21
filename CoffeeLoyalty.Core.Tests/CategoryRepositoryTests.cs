// Overview of what is checked in this file:
// 1. Adding a category and reading it back by ID and list.
// 2. Updating an existing category and persisting changes.
// 3. Rejecting duplicate category names.
// 4. Handling missing and invalid category IDs on read and update.
// 5. Generating new IDs independently of caller-supplied IDs and sorting results.
// 6. Updating an existing category without changing its values.

// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CategoryRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for CategoryRepository on the SQLite schema created by EF Core migrations.
public class CategoryRepositoryTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // CREATE AND READ (Database-generated IDs and saved values)
    // ==========================================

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

    // ==========================================
    // UPDATE (Persisting changes)
    // ==========================================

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

    // ==========================================
    // CONSTRAINTS (Unique category names)
    // ==========================================

    // Tries to add two categories with the same name.
    // EF Core wraps the SQLite unique constraint error in DbUpdateException.
    [Fact]
    public async Task DuplicateCategoryName_IsRejected()
    {
        await WithDatabaseAsync(async repository =>
        {
            // Add first category with name "Unique".
            await repository.AddAsync(new CustomerCategory("Unique"));

            // Try to add a second category with the same name.
            DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(
                () => repository.AddAsync(new CustomerCategory("Unique")));

            // Verify the exact SQLite constraint violation inside the EF Core exception.
            SqliteException sqliteError = Assert.IsType<SqliteException>(error.InnerException);
            Assert.Equal(19, sqliteError.SqliteErrorCode);
            Assert.Equal(2067, sqliteError.SqliteExtendedErrorCode);

            // Read all rows and check only one row remains.
            IReadOnlyList<CustomerCategory> all = await repository.GetAllAsync();
            Assert.Single(all);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Category Duplicate Name Check",
            [
                ("Duplicate rejected", error.GetType().Name, "REJECTED OK"),
                ("SQLite error code", sqliteError.SqliteErrorCode.ToString(), "19, CONSTRAINT OK"),
                ("SQLite extended error", sqliteError.SqliteExtendedErrorCode.ToString(), "2067, UNIQUE OK"),
                ("Rows in table", all.Count.ToString(), "SINGLE ROW OK")
            ]));
        });
    }

    // ==========================================
    // MISSING AND INVALID IDS (Null and false results)
    // ==========================================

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

            CustomerCategory? invalid = await repository.GetByIdAsync(0);
            bool invalidUpdated = await repository.UpdateAsync(new CustomerCategory("Invalid") { Id = 0 });
            Assert.Null(invalid);
            Assert.False(invalidUpdated);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Category Missing ID Check",
            [
                ("GetById(999)", found is null ? "null" : "found", "NULL OK"),
                ("Update(999)", updated.ToString(), "FALSE OK"),
                ("GetById(0)", invalid is null ? "null" : "found", "NULL OK"),
                ("Update(0)", invalidUpdated.ToString(), "FALSE OK")
            ]));
        });
    }

    // ==========================================
    // GENERATED IDS AND ORDER (Original repository behavior)
    // ==========================================

    [Fact]
    public async Task AddCategory_GeneratesNewIdAndReturnsCategoriesInIdOrder()
    {
        await WithDatabaseAsync(async repository =>
        {
            // The original insert never used an ID supplied by the caller.
            CustomerCategory first = new("Zebra", 1.25m, 20) { Id = 999 };
            int firstId = await repository.AddAsync(first);

            CustomerCategory second = new("Alpha", 2m, 50);
            int secondId = await repository.AddAsync(second);

            IReadOnlyList<CustomerCategory> all = await repository.GetAllAsync();

            Assert.True(firstId > 0);
            Assert.NotEqual(999, firstId);
            Assert.Equal(firstId, first.Id);
            Assert.True(secondId > firstId);
            Assert.Equal(new[] { firstId, secondId }, all.Select(category => category.Id));
            Assert.Equal(1.25m, all[0].BonusAccrualRate);

            _output.WriteLine(TestReportTableBuilder.Build("Category Generated ID And Order Check",
            [
                ("Supplied ID", "999", "IGNORED OK"),
                ("Generated first ID", firstId.ToString(), "CREATED OK"),
                ("Generated second ID", secondId.ToString(), "CREATED OK"),
                ("Returned IDs", string.Join(", ", all.Select(category => category.Id)), "ID ORDER OK"),
                ("First bonus rate", all[0].BonusAccrualRate.ToString(), "1.25 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // NO-CHANGE UPDATE (Preserves success for an existing row)
    // ==========================================

    [Fact]
    public async Task UpdateCategory_UnchangedValues_ReturnsTrue()
    {
        await WithDatabaseAsync(async repository =>
        {
            CustomerCategory category = new("Original", 2m, 100);
            int id = await repository.AddAsync(category);

            // EF Core can skip SQL UPDATE when tracked values remain unchanged.
            bool updated = await repository.UpdateAsync(category);
            CustomerCategory? saved = await repository.GetByIdAsync(id);

            Assert.True(updated);
            Assert.NotNull(saved);
            Assert.Equal("Original", saved.CategoryName);
            Assert.Equal(2m, saved.BonusAccrualRate);
            Assert.Equal(100, saved.UpgradeThreshold);

            _output.WriteLine(TestReportTableBuilder.Build("Category Unchanged Update Check",
            [
                ("Update result", updated.ToString(), "TRUE EXPECTED"),
                ("Category name", saved.CategoryName, "UNCHANGED OK"),
                ("Bonus accrual rate", saved.BonusAccrualRate.ToString(), "UNCHANGED OK"),
                ("Upgrade threshold", saved.UpgradeThreshold.ToString(), "UNCHANGED OK")
            ]));
        });
    }

    // ==========================================
    // TEST DATABASE (EF Core migrations without demo seed data)
    // ==========================================

    // Uses an isolated database under TestResults and applies the actual migrations.
    private static async Task WithDatabaseAsync(
        Func<CategoryRepository, Task> test)
    {
        using var database = new EfTestDatabase();

        await using (var context = database.Factory.CreateDbContext())
        {
            // Only create the schema; these tests require an empty CATEGORIES table.
            await context.Database.MigrateAsync();
        }

        CategoryRepository repository = new(database.Factory);
        await test(repository);
    }
}
