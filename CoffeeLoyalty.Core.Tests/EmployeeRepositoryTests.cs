// Overview of what is checked in this file:
// 1. Adding an employee and reading back the saved name, role, password hash, and active status.
// 2. Finding inactive employees by a trimmed name while preserving exact case matching.
// 3. Updating name, role, password hash, and active status.
// 4. Rejecting duplicate employee names through the database UNIQUE constraint.
// 5. Returning null or false for missing and invalid employee identifiers.
// 6. Rejecting missing password hashes on insert and update without changing stored data.
// 7. Generating new IDs independently of caller-supplied IDs and sorting the employee list.
// 8. Reporting success when updating an existing employee with unchanged values.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.EmployeeRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Validation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for EmployeeRepository using the EF Core SQLite schema.
public class EmployeeRepositoryTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // CREATE AND READ (Employee data and password hash)
    // ==========================================

    [Fact]
    public async Task AddAndGetEmployee_ReturnsSavedValues()
    {
        await WithDatabaseAsync(async repository =>
        {
            string hash = PasswordHasher.HashPassword("TestPassword!2026");
            Employee employee = new("O'Brien", UserRole.Manager, hash);

            int id = await repository.AddAsync(employee);
            Employee? saved = await repository.GetByIdAsync(id);
            IReadOnlyList<Employee> all = await repository.GetAllAsync();

            Assert.True(id > 0);
            Assert.Equal(id, employee.Id);
            Assert.NotNull(saved);
            Assert.Equal("O'Brien", saved.EmployeeName);
            Assert.Equal(UserRole.Manager, saved.EmployeeRole);
            Assert.Equal(hash, saved.EmployeePassword);
            Assert.True(saved.IsActive);

            bool passwordVerified = PasswordHasher.VerifyPassword(
                "TestPassword!2026", saved.EmployeePassword);

            Assert.True(passwordVerified);
            Assert.Single(all);

            // Report password verification results without printing passwords or hashes.
            _output.WriteLine(TestReportTableBuilder.Build(
                "Add and read employee: active Manager with valid password hash",
                [
                    ("Generated employee ID", id.ToString(), "Positive ID assigned"),
                    ("Saved employee name", saved.EmployeeName, "O'Brien expected"),
                    ("Saved employee role", saved.EmployeeRole.ToString(), "Manager expected"),
                    ("Employee active status", saved.IsActive.ToString(), "True expected"),
                    ("Password hash unchanged", (saved.EmployeePassword == hash).ToString(), "True expected"),
                    ("Password verified", passwordVerified.ToString(), "True, hash valid"),
                    ("Total employees", all.Count.ToString(), "1 employee expected")
                ]));
        });
    }

    // ==========================================
    // NAME LOOKUP (Inactive accounts and exact matching)
    // ==========================================

    [Fact]
    public async Task GetByName_ReturnsInactiveEmployee()
    {
        await WithDatabaseAsync(async repository =>
        {
            Employee employee = new(
                "cashier_test",
                UserRole.Cashier,
                PasswordHasher.HashPassword("TestPassword!2026"),
                isActive: false);

            await repository.AddAsync(employee);

            // Preserve exact matching after surrounding whitespace is removed.
            Employee? saved = await repository.GetByNameAsync(" cashier_test ");
            Employee? differentCase = await repository.GetByNameAsync("CASHIER_TEST");

            Assert.NotNull(saved);
            Assert.Equal(employee.Id, saved.Id);
            Assert.Equal(UserRole.Cashier, saved.EmployeeRole);
            Assert.False(saved.IsActive);
            Assert.Null(differentCase);

            _output.WriteLine(TestReportTableBuilder.Build(
                "Lookup by padded name: inactive Cashier found",
                [
                    ("Search query", "' cashier_test '", "Whitespace trimmed"),
                    ("Matched employee ID", saved.Id.ToString(), $"Matches inserted ID {employee.Id}"),
                    ("Matched employee role", saved.EmployeeRole.ToString(), "Cashier expected"),
                    ("Active status in database", saved.IsActive.ToString(), "False preserved"),
                    ("Lookup with different case", differentCase?.EmployeeName ?? "null", "null, exact match")
                ]));
        });
    }

    // ==========================================
    // UPDATE (Role, credentials and account status)
    // ==========================================

    [Fact]
    public async Task UpdateEmployee_PersistsChanges()
    {
        await WithDatabaseAsync(async repository =>
        {
            Employee employee = new(
                "original", UserRole.Cashier,
                PasswordHasher.HashPassword("OriginalPassword!2026"));

            await repository.AddAsync(employee);

            string newHash = PasswordHasher.HashPassword("UpdatedPassword!2026");

            employee.EmployeeName = "updated";
            employee.EmployeeRole = UserRole.Manager;
            employee.EmployeePassword = newHash;
            employee.IsActive = false;

            bool updated = await repository.UpdateAsync(employee);
            Employee? saved = await repository.GetByIdAsync(employee.Id);

            Assert.True(updated);
            Assert.NotNull(saved);
            Assert.Equal("updated", saved.EmployeeName);
            Assert.Equal(UserRole.Manager, saved.EmployeeRole);
            Assert.Equal(newHash, saved.EmployeePassword);
            Assert.False(saved.IsActive);

            bool newPasswordVerified = PasswordHasher.VerifyPassword(
                "UpdatedPassword!2026", saved.EmployeePassword);
            bool oldPasswordVerified = PasswordHasher.VerifyPassword(
                "OriginalPassword!2026", saved.EmployeePassword);

            Assert.True(newPasswordVerified);
            Assert.False(oldPasswordVerified);

            _output.WriteLine(TestReportTableBuilder.Build(
                "Update employee: role, credentials and account status",
                [
                    ("Update result", updated.ToString(), "True expected"),
                    ("Updated employee name", saved.EmployeeName, "updated expected"),
                    ("Updated employee role", saved.EmployeeRole.ToString(), "Manager expected"),
                    ("New hash saved unchanged", (saved.EmployeePassword == newHash).ToString(), "True expected"),
                    ("New password verified", newPasswordVerified.ToString(), "True expected"),
                    ("Old password verified", oldPasswordVerified.ToString(), "False expected"),
                    ("Updated active status", saved.IsActive.ToString(), "False, deactivated")
                ]));
        });
    }

    // ==========================================
    // DATABASE CONSTRAINTS (Unique employee names)
    // ==========================================

    [Fact]
    public async Task DuplicateEmployeeName_IsRejected()
    {
        await WithDatabaseAsync(async repository =>
        {
            string hash = PasswordHasher.HashPassword("TestPassword!2026");
            await repository.AddAsync(new Employee("duplicate", UserRole.Cashier, hash));

            // SaveChangesAsync wraps the SQLite constraint error in DbUpdateException.
            DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(
                () => repository.AddAsync(new Employee("duplicate", UserRole.Manager, hash)));

            SqliteException sqliteError = Assert.IsType<SqliteException>(exception.InnerException);
            Assert.Equal(19, sqliteError.SqliteErrorCode);
            Assert.Equal(2067, sqliteError.SqliteExtendedErrorCode);

            IReadOnlyList<Employee> all = await repository.GetAllAsync();
            Employee original = Assert.Single(all);
            Assert.Equal(UserRole.Cashier, original.EmployeeRole);

            _output.WriteLine(TestReportTableBuilder.Build(
                "Duplicate employee name: second insert rejected",
                [
                    ("Duplicate name attempted", "duplicate", "Rejected by UNIQUE"),
                    ("Exception type", exception.GetType().Name, "DbUpdateException expected"),
                    ("SQLite error code", sqliteError.SqliteErrorCode.ToString(), "19, CONSTRAINT"),
                    ("SQLite extended error", sqliteError.SqliteExtendedErrorCode.ToString(), "2067, UNIQUE"),
                    ("Total employees", all.Count.ToString(), "1 employee expected"),
                    ("Original employee role", original.EmployeeRole.ToString(), "Cashier preserved")
                ]));
        });
    }

    // ==========================================
    // MISSING AND INVALID IDS (Null and false results)
    // ==========================================

    [Fact]
    public async Task MissingEmployee_ReturnsNullOrFalse()
    {
        await WithDatabaseAsync(async repository =>
        {
            Employee? byUnknownId = await repository.GetByIdAsync(999);
            Employee? byZeroId = await repository.GetByIdAsync(0);
            Employee? byBlankName = await repository.GetByNameAsync(" ");
            Employee? byUnknownName = await repository.GetByNameAsync("unknown");

            Assert.Null(byUnknownId);
            Assert.Null(byZeroId);
            Assert.Null(byBlankName);
            Assert.Null(byUnknownName);

            string hash = PasswordHasher.HashPassword("TestPassword!2026");

            Employee missing = new("unknown", UserRole.Cashier, hash) { Id = 999 };
            Employee invalid = new("invalid", UserRole.Cashier, hash) { Id = 0 };

            bool updatedMissing = await repository.UpdateAsync(missing);
            bool updatedInvalid = await repository.UpdateAsync(invalid);

            Assert.False(updatedMissing);
            Assert.False(updatedInvalid);

            _output.WriteLine(TestReportTableBuilder.Build(
                "Non-existent employees: lookups and updates",
                [
                    ("GetByIdAsync(999)", byUnknownId?.EmployeeName ?? "null", "null, not found"),
                    ("GetByIdAsync(0)", byZeroId?.EmployeeName ?? "null", "null, invalid ID"),
                    ("GetByNameAsync(blank)", byBlankName?.EmployeeName ?? "null", "null, blank input"),
                    ("GetByNameAsync(unknown)", byUnknownName?.EmployeeName ?? "null", "null, not found"),
                    ("UpdateAsync(Id=999)", updatedMissing.ToString(), "False expected"),
                    ("UpdateAsync(Id=0)", updatedInvalid.ToString(), "False expected")
                ]));
        });
    }

    // ==========================================
    // PASSWORD HASH VALIDATION (Reject missing credentials)
    // ==========================================

    [Fact]
    public async Task MissingPasswordHash_IsRejected()
    {
        await WithDatabaseAsync(async repository =>
        {
            Employee employee = new("no_hash", UserRole.Cashier);

            // The repository must reject a missing hash before inserting a record.
            ArgumentException addError = await Assert.ThrowsAsync<ArgumentException>(
                () => repository.AddAsync(employee));

            Assert.Contains(CoreResources.ValEmployeePasswordHashRequired, addError.Message);

            int countAfterRejectedInsert = (await repository.GetAllAsync()).Count;
            Assert.Equal(0, countAfterRejectedInsert);

            // A rejected update must also preserve the existing valid credential.
            string originalHash = PasswordHasher.HashPassword("TestPassword!2026");
            Employee stored = new("original", UserRole.Cashier, originalHash);
            await repository.AddAsync(stored);

            stored.EmployeeName = "changed";
            stored.EmployeePassword = null;

            ArgumentException updateError = await Assert.ThrowsAsync<ArgumentException>(
                () => repository.UpdateAsync(stored));

            Assert.Contains(CoreResources.ValEmployeePasswordHashRequired, updateError.Message);

            Employee? saved = await repository.GetByIdAsync(stored.Id);
            Assert.NotNull(saved);
            Assert.Equal("original", saved.EmployeeName);
            Assert.Equal(originalHash, saved.EmployeePassword);

            int countAfterRejectedUpdate = (await repository.GetAllAsync()).Count;
            Assert.Equal(1, countAfterRejectedUpdate);

            _output.WriteLine(TestReportTableBuilder.Build(
                "Missing password hash: rejected insert and update",
                [
                    ("Insert exception", addError.GetType().Name, "ArgumentException expected"),
                    ("Rows after rejected insert", countAfterRejectedInsert.ToString(), "0 expected"),
                    ("Update exception", updateError.GetType().Name, "ArgumentException expected"),
                    ("Rows after rejected update", countAfterRejectedUpdate.ToString(), "1 expected"),
                    ("Original employee name", saved.EmployeeName, "original preserved"),
                    ("Original hash preserved", (saved.EmployeePassword == originalHash).ToString(), "True expected")
                ]));
        });
    }

    // ==========================================
    // GENERATED IDS AND ORDER (Original insert behavior)
    // ==========================================

    [Fact]
    public async Task AddEmployee_GeneratesNewIdAndReturnsEmployeesInIdOrder()
    {
        await WithDatabaseAsync(async repository =>
        {
            string hash = PasswordHasher.HashPassword("TestPassword!2026");

            Employee first = new("Zebra", UserRole.Manager, hash) { Id = 999 };
            Employee second = new("Alpha", UserRole.Cashier, hash);

            int firstId = await repository.AddAsync(first);
            int secondId = await repository.AddAsync(second);

            IReadOnlyList<Employee> all = await repository.GetAllAsync();

            Assert.True(firstId > 0);
            Assert.NotEqual(999, firstId);
            Assert.Equal(firstId, first.Id);
            Assert.True(secondId > firstId);
            Assert.Equal(secondId, second.Id);
            Assert.Equal(new[] { firstId, secondId }, all.Select(employee => employee.Id));

            _output.WriteLine(TestReportTableBuilder.Build(
                "Employee generated IDs and ordering",
                [
                    ("Supplied ID", "999", "Ignored"),
                    ("Generated first ID", firstId.ToString(), "Positive ID assigned"),
                    ("Generated second ID", secondId.ToString(), "Positive ID assigned"),
                    ("Returned employee IDs", string.Join(", ", all.Select(employee => employee.Id)), "ID order preserved")
                ]));
        });
    }

    // ==========================================
    // NO-CHANGE UPDATE (Preserves success for an existing row)
    // ==========================================

    [Fact]
    public async Task UpdateEmployee_UnchangedValues_ReturnsTrue()
    {
        await WithDatabaseAsync(async repository =>
        {
            string hash = PasswordHasher.HashPassword("TestPassword!2026");
            Employee employee = new("original", UserRole.Manager, hash);

            int id = await repository.AddAsync(employee);

            bool updated = await repository.UpdateAsync(employee);
            Employee? saved = await repository.GetByIdAsync(id);

            Assert.True(updated);
            Assert.NotNull(saved);
            Assert.Equal("original", saved.EmployeeName);
            Assert.Equal(UserRole.Manager, saved.EmployeeRole);
            Assert.Equal(hash, saved.EmployeePassword);
            Assert.True(saved.IsActive);

            _output.WriteLine(TestReportTableBuilder.Build(
                "Employee unchanged update",
                [
                    ("Update result", updated.ToString(), "True expected"),
                    ("Employee name", saved.EmployeeName, "Unchanged"),
                    ("Employee role", saved.EmployeeRole.ToString(), "Manager preserved"),
                    ("Password hash unchanged", (saved.EmployeePassword == hash).ToString(), "True expected"),
                    ("Active status", saved.IsActive.ToString(), "True preserved")
                ]));
        });
    }

    // ==========================================
    // TEST DATABASE (EF Core migrations without demo seed data)
    // ==========================================

    private static async Task WithDatabaseAsync(
        Func<EmployeeRepository, Task> test)
    {
        using var database = new EfTestDatabase();

        await using (var context = database.Factory.CreateDbContext())
        {
            // Apply the actual migrations without inserting demo employees.
            await context.Database.MigrateAsync();
        }

        EmployeeRepository repository = new(database.Factory);
        await test(repository);
    }
}
