// Overview of what is checked in this file:
// 1. A fresh EF database initializes twice without duplicating employeeID or logs.
// 2. A legacy database is rejected and its original LOGS schema and rows are preserved.
// 3. A new log stores the employee ID independently from the affected object ID.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.LogEmployeeMigrationTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Models;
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

        // Query SQLite metadata through EF Core to check the physical schema.
        await using var context = database.Factory.CreateDbContext();
        long matches = await context.Database.SqlQueryRaw<long>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('LOGS') WHERE name = 'employeeID'")
            .SingleAsync();

        int logCount = await context.Logs.CountAsync();

        Assert.Equal(1L, matches);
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

        // SQL is intentional here: create a pre-EF schema that the current model cannot represent.
        await using (var legacyContext = database.Factory.CreateDbContext())
        {
            await legacyContext.Database.ExecuteSqlRawAsync("""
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
                """);
        }

        var initializer = new DatabaseInitializer(database.Factory, new SeedDataFactory());

        // Both attempts must reject the database instead of applying the initial migration.
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(initializer.Initialize);
        Assert.Contains("created before EF Core", error.Message);
        Assert.Throws<InvalidOperationException>(initializer.Initialize);

        // Inspect only the legacy physical schema and rows without applying migrations.
        await using var verifyContext = database.Factory.CreateDbContext();

        long objectId = await verifyContext.Database.SqlQueryRaw<long>(
            "SELECT objectID AS Value FROM LOGS WHERE description = 'Legacy event'")
            .SingleAsync();
        Assert.Equal(15L, objectId);

        long logCount = await verifyContext.Database.SqlQueryRaw<long>(
            "SELECT COUNT(*) AS Value FROM LOGS")
            .SingleAsync();
        Assert.Equal(1L, logCount);

        long employeeColumnCount = await verifyContext.Database.SqlQueryRaw<long>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('LOGS') WHERE name = 'employeeID'")
            .SingleAsync();
        Assert.Equal(0L, employeeColumnCount);

        long historyTables = await verifyContext.Database.SqlQueryRaw<long>(
            "SELECT COUNT(*) AS Value FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'")
            .SingleAsync();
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
