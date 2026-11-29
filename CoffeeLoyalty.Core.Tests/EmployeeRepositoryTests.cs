// Overview of what is checked in this file:
// 1. Adding an employee and reading back saved name, role, password hash, and active status.
// 2. Looking up an inactive employee by name with surrounding whitespace trimmed.
// 3. Updating an employee's name, role, password hash, and active status in the database.
// 4. Rejecting duplicate employee names via SQLite unique constraint error.
// 5. Returning null or false when querying or updating non-existent employees.
// 6. Rejecting an employee insert when the password hash is missing.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.EmployeeRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Validation;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

public class EmployeeRepositoryTests(ITestOutputHelper output) // Defines integration test class for EmployeeRepository with test output helper
{
    private readonly ITestOutputHelper _output = output; // Stores xUnit output helper for printing summary tables

    [Fact] // Marks method as an xUnit fact test
    public async Task AddAndGetEmployee_ReturnsSavedValues() // Verifies adding an employee persists all fields and returns them on lookup
    {
        await WithDatabaseAsync(async repository => // Executes test against an isolated temporary SQLite database
        {
            string hash = PasswordHasher.HashPassword("TestPassword!2026"); // Hashes test password before storing
            Employee employee = new("O'Brien", UserRole.Manager, hash); // Creates Manager employee instance with apostrophe in name

            int id = await repository.AddAsync(employee); // Inserts employee into database and captures generated ID
            Employee? saved = await repository.GetByIdAsync(id); // Retrieves saved employee by generated ID
            IReadOnlyList<Employee> all = await repository.GetAllAsync(); // Loads all employees from repository

            Assert.True(id > 0); // Asserts generated employee ID is positive
            Assert.Equal(id, employee.Id); // Asserts generated ID was assigned back to entity
            Assert.NotNull(saved); // Asserts saved employee was found
            Assert.Equal("O'Brien", saved.EmployeeName); // Asserts saved employee name matches input
            Assert.Equal(UserRole.Manager, saved.EmployeeRole); // Asserts saved role is Manager
            Assert.Equal(hash, saved.EmployeePassword); // Asserts saved password hash matches input
            Assert.True(saved.IsActive); // Asserts new employee defaults to active
            Assert.True(PasswordHasher.VerifyPassword( // Verifies plain password matches stored hash
                "TestPassword!2026", saved.EmployeePassword)); // Passes raw password and saved hash
            Assert.Single(all); // Asserts exactly one employee exists in database

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Add and read employee: O'Brien saved as active Manager with valid password hash", // Explains what this test checks above the table
                [
                    ("Generated employee ID", id.ToString(), "Positive ID assigned"), // Records generated employee ID
                    ("Saved employee name", saved.EmployeeName, "O'Brien"), // Records saved employee name
                    ("Saved employee role", saved.EmployeeRole.ToString(), "Manager"), // Records saved employee role
                    ("Whether saved employee is active", saved.IsActive.ToString(), "True (active by default)"), // Records active flag
                    ("Whether password hash verifies original password", PasswordHasher.VerifyPassword("TestPassword!2026", saved.EmployeePassword).ToString(), "True (hash valid)"), // Records password verification check
                    ("Total employees stored in database", all.Count.ToString(), "1 employee saved") // Records total row count
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task GetByName_ReturnsInactiveEmployee() // Verifies GetByNameAsync trims whitespace and returns inactive employees
    {
        await WithDatabaseAsync(async repository => // Executes test against an isolated temporary SQLite database
        {
            Employee employee = new( // Creates inactive Cashier employee instance
                "cashier_test", // Employee login name
                UserRole.Cashier, // Cashier role
                PasswordHasher.HashPassword("TestPassword!2026"), // Hashed password
                isActive: false); // Marks employee as inactive

            await repository.AddAsync(employee); // Inserts inactive employee into database

            Employee? saved = // Queries employee by name with leading and trailing spaces
                await repository.GetByNameAsync(" cashier_test "); // Calls GetByNameAsync with padded string

            Assert.NotNull(saved); // Asserts inactive employee was returned
            Assert.Equal(employee.Id, saved.Id); // Asserts returned ID matches inserted employee ID
            Assert.Equal(UserRole.Cashier, saved.EmployeeRole); // Asserts returned role is Cashier
            Assert.False(saved.IsActive); // Asserts inactive status was preserved

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Lookup by padded name: inactive Cashier 'cashier_test' found despite surrounding spaces", // Explains what this test checks above the table
                [
                    ("Search query passed to GetByNameAsync", "' cashier_test '", "Trimmed to 'cashier_test'"), // Records input search string
                    ("Whether employee was found", (saved is not null).ToString(), "True (record found)"), // Records lookup match result
                    ("Matched employee ID", saved.Id.ToString(), $"Matches inserted ID {employee.Id}"), // Records matched employee ID
                    ("Matched employee role", saved.EmployeeRole.ToString(), "Cashier"), // Records matched role
                    ("Whether inactive status was preserved", (!saved.IsActive).ToString(), "True (IsActive = False)") // Records inactive status check
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task UpdateEmployee_PersistsChanges() // Verifies UpdateAsync persists changes to name, role, password, and active flag
    {
        await WithDatabaseAsync(async repository => // Executes test against an isolated temporary SQLite database
        {
            Employee employee = new( // Creates initial active Cashier employee
                "original", // Initial employee name
                UserRole.Cashier, // Initial role
                PasswordHasher.HashPassword("OriginalPassword!2026")); // Initial password hash

            await repository.AddAsync(employee); // Inserts initial employee into database

            string newHash = // Generates new password hash for update
                PasswordHasher.HashPassword("UpdatedPassword!2026"); // Hashes updated password

            employee.EmployeeName = "updated"; // Changes employee name
            employee.EmployeeRole = UserRole.Manager; // Promotes role to Manager
            employee.EmployeePassword = newHash; // Sets updated password hash
            employee.IsActive = false; // Deactivates employee account

            bool updated = await repository.UpdateAsync(employee); // Persists employee changes to database
            Employee? saved = await repository.GetByIdAsync(employee.Id); // Reloads employee from database by ID

            Assert.True(updated); // Asserts UpdateAsync returned true
            Assert.NotNull(saved); // Asserts reloaded employee exists
            Assert.Equal("updated", saved.EmployeeName); // Asserts updated name was saved
            Assert.Equal(UserRole.Manager, saved.EmployeeRole); // Asserts updated role was saved
            Assert.Equal(newHash, saved.EmployeePassword); // Asserts updated password hash was saved
            Assert.False(saved.IsActive); // Asserts deactivated status was saved

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Update employee record: name, role, password hash, and active status persisted", // Explains what this test checks above the table
                [
                    ("Whether UpdateAsync reported success", updated.ToString(), "True (row updated)"), // Records update return flag
                    ("Updated employee name in database", saved.EmployeeName, "updated"), // Records updated name
                    ("Updated employee role in database", saved.EmployeeRole.ToString(), "Manager"), // Records updated role
                    ("Whether updated password hash was stored", (saved.EmployeePassword == newHash).ToString(), "True (new hash saved)"), // Records password hash update check
                    ("Updated IsActive flag in database", saved.IsActive.ToString(), "False (deactivated)") // Records updated active status
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task DuplicateEmployeeName_IsRejected() // Verifies database rejects duplicate employee names with SQLite constraint error
    {
        await WithDatabaseAsync(async repository => // Executes test against an isolated temporary SQLite database
        {
            string hash = PasswordHasher.HashPassword("TestPassword!2026"); // Hashes shared password for test employees

            await repository.AddAsync( // Inserts first employee named "duplicate"
                new Employee("duplicate", UserRole.Cashier, hash)); // Creates first employee record

            SqliteException exception = await Assert.ThrowsAsync<SqliteException>( // Asserts second insert with same name throws SqliteException
                () => repository.AddAsync( // Attempts to insert second employee with duplicate name
                    new Employee("duplicate", UserRole.Manager, hash))); // Creates duplicate-named employee

            Assert.Equal(19, exception.SqliteErrorCode); // Asserts SQLite constraint violation error code 19
            Assert.Single(await repository.GetAllAsync()); // Asserts only the first employee remains in database

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Duplicate employee name: second insert rejected with SQLite constraint error 19", // Explains what this test checks above the table
                [
                    ("Duplicate name attempted", "duplicate", "Rejected by UNIQUE constraint"), // Records duplicate name
                    ("Exception type thrown", exception.GetType().Name, "SqliteException"), // Records thrown exception type
                    ("SQLite error code returned", exception.SqliteErrorCode.ToString(), "19 (SQLITE_CONSTRAINT)"), // Records SQLite error code
                    ("Total employees remaining in database", (await repository.GetAllAsync()).Count.ToString(), "1 (second insert blocked)") // Records remaining row count
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task MissingEmployee_ReturnsNullOrFalse() // Verifies lookups return null and update returns false for missing employees
    {
        await WithDatabaseAsync(async repository => // Executes test against an isolated temporary SQLite database
        {
            Employee? byUnknownId = await repository.GetByIdAsync(999); // Queries non-existent positive ID 999
            Employee? byZeroId = await repository.GetByIdAsync(0); // Queries invalid ID 0
            Employee? byBlankName = await repository.GetByNameAsync(" "); // Queries whitespace-only employee name
            Employee? byUnknownName = await repository.GetByNameAsync("unknown"); // Queries non-existent employee name

            Assert.Null(byUnknownId); // Asserts ID 999 returns null
            Assert.Null(byZeroId); // Asserts ID 0 returns null
            Assert.Null(byBlankName); // Asserts blank name returns null
            Assert.Null(byUnknownName); // Asserts unknown name returns null

            Employee missing = new( // Creates employee model with non-existent ID 999
                "unknown", // Employee name
                UserRole.Cashier, // Employee role
                PasswordHasher.HashPassword("TestPassword!2026")) // Valid password hash
            {
                Id = 999 // Sets non-existent database ID
            };

            bool updated = await repository.UpdateAsync(missing); // Attempts to update non-existent employee record
            Assert.False(updated); // Asserts UpdateAsync returns false when no row matches

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Non-existent employees: GetById/GetByName return null and UpdateAsync returns false", // Explains what this test checks above the table
                [
                    ("GetByIdAsync(999) result", byUnknownId?.EmployeeName ?? "null", "null (not found)"), // Records lookup by ID 999
                    ("GetByIdAsync(0) result", byZeroId?.EmployeeName ?? "null", "null (invalid ID)"), // Records lookup by ID 0
                    ("GetByNameAsync(\" \") result", byBlankName?.EmployeeName ?? "null", "null (blank input)"), // Records lookup by whitespace
                    ("GetByNameAsync(\"unknown\") result", byUnknownName?.EmployeeName ?? "null", "null (unknown name)"), // Records lookup by unknown name
                    ("UpdateAsync(Id=999) result", updated.ToString(), "False (no row updated)") // Records update result for missing ID
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task MissingPasswordHash_IsRejected() // Verifies AddAsync rejects an employee without a password hash
    {
        await WithDatabaseAsync(async repository => // Executes test against an isolated temporary SQLite database
        {
            Employee employee = new("no_hash", UserRole.Cashier); // Creates employee without setting password hash

            ArgumentException exception = // Asserts AddAsync throws ArgumentException when password hash is missing
                await Assert.ThrowsAsync<ArgumentException>( // Captures thrown ArgumentException
                    () => repository.AddAsync(employee)); // Attempts to add employee without password hash

            Assert.Contains( // Asserts exception message matches expected validation resource text
                CoreResources.ValEmployeePasswordHashRequired, // Expected validation message constant
                exception.Message); // Actual exception message

            Assert.Empty(await repository.GetAllAsync()); // Asserts no employee row was written to database

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Missing password hash: AddAsync throws ArgumentException and writes nothing to database", // Explains what this test checks above the table
                [
                    ("Employee name attempted without hash", employee.EmployeeName, "no_hash"), // Records attempted employee name
                    ("Exception type thrown", exception.GetType().Name, "ArgumentException"), // Records thrown exception type
                    ("Whether expected validation message was returned", exception.Message.Contains(CoreResources.ValEmployeePasswordHashRequired).ToString(), "True (message matched)"), // Records validation message check
                    ("Employees stored in database", (await repository.GetAllAsync()).Count.ToString(), "0 (no write occurred)") // Records database row count
                ]));
        });
    }

    // Creates a temporary SQLite database using the real employees schema.
    private static async Task WithDatabaseAsync( // Creates isolated SQLite database with real EmployeesSchema.sql and cleans up afterward
        Func<EmployeeRepository, Task> test) // Test delegate receiving configured EmployeeRepository
    {
        string databasePath = Path.Combine( // Builds unique temporary SQLite file path
            Path.GetTempPath(), // Uses OS temporary directory
            $"coffeeloyalty_employee_{Guid.NewGuid():N}.db"); // Generates unique database file name

        try // Ensures temporary database file and pool are cleaned up after test
        {
            SqliteConnectionFactory factory = new(databasePath); // Creates SQLite connection factory for temporary database

            await using (SqliteConnection connection = // Opens SQLite connection to initialize schema
                factory.OpenConnection()) // Obtains open connection from factory
            {
                var assembly = typeof(DatabaseInitializer).Assembly; // Gets assembly containing embedded SQL schema resources

                await using Stream schemaStream = // Loads embedded EmployeesSchema.sql resource stream
                    assembly.GetManifestResourceStream( // Finds embedded resource by manifest name
                        "CoffeeLoyalty.Core.data.schemas.EmployeesSchema.sql") // Full resource name for employees schema
                    ?? throw new InvalidOperationException( // Throws if embedded schema resource is missing
                        "Employees schema resource not found."); // Error message for missing resource

                using StreamReader reader = new(schemaStream); // Creates reader for SQL schema stream
                string schema = await reader.ReadToEndAsync(); // Reads entire SQL schema script

                await using SqliteCommand command = // Creates SQLite command to execute schema script
                    connection.CreateCommand(); // Instantiates command on open connection

                command.CommandText = schema; // Assigns SQL schema text to command
                await command.ExecuteNonQueryAsync(); // Executes schema creation SQL in database
            }

            EmployeeRepository repository = new(factory); // Creates EmployeeRepository backed by temporary database
            await test(repository); // Runs test callback against repository
        }
        finally // Executes cleanup even if test assertions fail
        {
            TestDatabasePool.Clear(databasePath); // Clears pooled SQLite connections for temporary file

            if (File.Exists(databasePath)) // Checks whether temporary database file exists
            {
                File.Delete(databasePath); // Deletes temporary SQLite file from disk
            }
        }
    }
}