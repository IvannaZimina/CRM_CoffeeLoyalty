// Overview of what is checked in this file:
// 1. A fresh EF database initializes twice without duplicating employeeID or logs.
// 2. A legacy database is rejected and its original LOGS schema and rows are preserved.
// 3. A new log stores the employee ID independently from the affected object ID.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.LogEmployeeMigrationTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for EF Core log schema and employee references.
public sealed class LogEmployeeMigrationTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // FRESH DATABASE (Log schema and repeated initialization)
    // ==========================================

    [Fact]
    public async Task FreshDatabase_InitializesTwiceWithEmployeeIdColumn()
    {
        using var database = new EfTestDatabase();

        var initializer = new DatabaseInitializer(database.Factory, new SeedDataFactory());
        initializer.Initialize();
        initializer.Initialize();

        // Uses SQLite metadata to check the actual physical database schema.
        await using var connection =
            new SqliteConnectionFactory(database.DatabasePath).OpenConnection();
        await using var command = connection.CreateCommand();

        command.CommandText = "PRAGMA table_info(LOGS);";
        int matches = 0;

        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                if (reader.GetString(1) == "employeeID")
                {
                    matches++;
                }
            }
        }

        await using var context = database.Factory.CreateDbContext();
        int logCount = await context.Logs.CountAsync();

        Assert.Equal(1, matches);
        Assert.Equal(2, logCount);

        _output.WriteLine(TestReportTableBuilder.Build(
            "Fresh Database Log Schema",
            [
                ("Initialization runs", "2", "Idempotency checked"),
                ("employeeID columns", matches.ToString(), "1, no duplicate column"),
                ("Seeded log entries", logCount.ToString(), "2, no duplicate logs")
            ]));
    }

    // ==========================================
    // LEGACY DATABASE PROTECTION (Original schema and data)
    // ==========================================

    [Fact]
    public async Task LegacyDatabase_IsRefusedAndPreserved()
    {
        using var database = new EfTestDatabase();

        // Raw SQL prepares the old LOGS schema without employeeID.
        await using (var connection =
            new SqliteConnectionFactory(database.DatabasePath).OpenConnection())
        {
            await using var command = connection.CreateCommand();

            command.CommandText = """
                CREATE TABLE LOGS (
                    logID INTEGER PRIMARY KEY AUTOINCREMENT,
                    objectID INTEGER,
                    objectType TEXT NOT NULL,
                    actionType TEXT NOT NULL,
                    description TEXT NOT NULL,
                    timeStamp TEXT NOT NULL
                );

                INSERT INTO LOGS (
                    objectID, objectType, actionType, description, timeStamp
                )
                VALUES (
                    15, 'DRINKS', 'DrinkUpdated', 'Legacy event',
                    '2026-01-02T10:00:00Z'
                );
                """;

            await command.ExecuteNonQueryAsync();
        }

        var initializer = new DatabaseInitializer(database.Factory, new SeedDataFactory());

        // Both attempts must reject the database instead of applying the initial migration.
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(initializer.Initialize);
        Assert.Contains("created before EF Core", error.Message);
        Assert.Throws<InvalidOperationException>(initializer.Initialize);

        await using var verifyConnection =
            new SqliteConnectionFactory(database.DatabasePath).OpenConnection();
        await using var verify = verifyConnection.CreateCommand();

        verify.CommandText = "SELECT objectID FROM LOGS WHERE description = 'Legacy event';";
        long objectId = Convert.ToInt64(await verify.ExecuteScalarAsync());
        Assert.Equal(15L, objectId);

        verify.CommandText = "SELECT COUNT(*) FROM LOGS;";
        long logCount = Convert.ToInt64(await verify.ExecuteScalarAsync());
        Assert.Equal(1L, logCount);

        verify.CommandText = """
            SELECT COUNT(*) FROM pragma_table_info('LOGS')
            WHERE name = 'employeeID';
            """;
        long employeeColumnCount = Convert.ToInt64(await verify.ExecuteScalarAsync());
        Assert.Equal(0L, employeeColumnCount);

        verify.CommandText = """
            SELECT COUNT(*) FROM sqlite_master
            WHERE type = 'table' AND name = '__EFMigrationsHistory';
            """;
        long historyTables = Convert.ToInt64(await verify.ExecuteScalarAsync());
        Assert.Equal(0L, historyTables);

        _output.WriteLine(TestReportTableBuilder.Build(
            "Legacy Database Refusal and Preservation",
            [
                ("Initialization attempts", "2", "Both rejected"),
                ("Legacy object ID", objectId.ToString(), "15 preserved"),
                ("Legacy log count", logCount.ToString(), "1 preserved"),
                ("employeeID columns", employeeColumnCount.ToString(), "0, schema unchanged"),
                ("EF migration history tables", historyTables.ToString(), "0, no EF migration applied")
            ]));
    }

    // ==========================================
    // EMPLOYEE AND OBJECT REFERENCES (Audit actor and target)
    // ==========================================

    [Fact]
    public async Task NewDatabase_StoresEmployeeAndObjectIndependently()
    {
        using var database = new EfTestDatabase();
        new DatabaseInitializer(database.Factory, new SeedDataFactory()).Initialize();

        await using var context = database.Factory.CreateDbContext();

        int employeeId = (await context.Employees.FirstAsync()).Id;
        const int affectedObjectId = 15;

        // Stores the actor separately from the affected business object.
        LogEntry entry = new(
            "DRINKS",
            "DrinkUpdated",
            "New event",
            objectId: affectedObjectId,
            employeeId: employeeId);

        context.Logs.Add(entry);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        LogEntry saved = await context.Logs.SingleAsync(x => x.Description == "New event");

        Assert.True(saved.Id > 0);
        Assert.True(employeeId > 0);
        Assert.Equal(employeeId, saved.EmployeeId);
        Assert.Equal(affectedObjectId, saved.ObjectId);

        _output.WriteLine(TestReportTableBuilder.Build(
            "Log Employee and Object Reference Check",
            [
                ("Generated log ID", saved.Id.ToString(), "Positive ID"),
                ("Submitted employee ID", employeeId.ToString(), "Actor"),
                ("Stored employee ID", saved.EmployeeId?.ToString() ?? "null", $"Matches {employeeId}"),
                ("Submitted object ID", affectedObjectId.ToString(), "Affected object"),
                ("Stored object ID", saved.ObjectId?.ToString() ?? "null", $"Matches {affectedObjectId}")
            ]));
    }
}
