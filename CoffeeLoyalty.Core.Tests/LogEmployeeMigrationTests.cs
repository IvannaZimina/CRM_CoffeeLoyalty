// Overview of what is checked in this file:
// 1. Initializing a fresh database twice creates a single employeeID column in LOGS and seeds log entries.
// 2. Migrating a legacy LOGS table (without employeeID) twice preserves old records with null EmployeeId and allows storing employeeId on new log entries.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.LogEmployeeMigrationTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

public class LogEmployeeMigrationTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output; // Stores xUnit output helper for printing summary tables

    [Fact] // Marks method as an xUnit fact test
    public async Task FreshDatabase_InitializesTwiceWithEmployeeIdColumn()  // Verifies idempotent fresh DB initialization adds employeeID once and seeds logs
    {
        await WithTemporaryDatabaseAsync(async factory =>                   // Runs test against an isolated temporary SQLite database
        {
            DatabaseInitializer initializer = new(factory, new SeedDataFactory()); // Creates database initializer with seed data factory
            initializer.Initialize(); // Runs first database initialization
            initializer.Initialize(); // Runs second initialization to verify idempotency

            await using SqliteConnection connection = factory.OpenConnection(); // Opens SQLite connection to inspect table schema
            await using SqliteCommand command = connection.CreateCommand();     // Creates command for PRAGMA table_info
            command.CommandText = "PRAGMA table_info(LOGS);";                   // Queries column metadata for LOGS table

            int matches = 0; // Counts how many times employeeID column appears in LOGS
            await using (SqliteDataReader reader = await command.ExecuteReaderAsync()) // Executes PRAGMA table_info reader
            {
                while (await reader.ReadAsync())                // Iterates over returned table columns
                {
                    if (reader.GetString(1) == "employeeID")    // Checks column name at index 1
                    {
                        matches++;                              // Increments employeeID column match counter
                    }
                }
            }

            IReadOnlyList<LogEntry> allLogs = await new LogRepository(factory).GetAllAsync(); // Loads all seeded log entries from LOGS

            Assert.Equal(1, matches); // Asserts employeeID column exists exactly once
            Assert.NotEmpty(allLogs); // Asserts seed log entries were created

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Fresh database initialized twice: employeeID column appears once in LOGS and seed logs exist", // Explains what this test checks above the table
                [
                    ("Initialization runs executed", "2 (Initialize x 2)", "Idempotent initialization checked"), // Records number of initialization runs
                    ("How many times employeeID exists in LOGS", matches.ToString(), "1 (no duplicate column)"), // Records employeeID column count
                    ("Whether seed log entries were created in LOGS", (allLogs.Count > 0).ToString(), $"{allLogs.Count} log rows present") // Records seeded logs check
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task LegacyDatabase_MigratesTwiceAndPreservesOldHistory()  // Verifies legacy LOGS migrates twice, keeps old rows intact, and saves actor ID on new logs
    {
        await WithTemporaryDatabaseAsync(async factory =>                   // Runs test against an isolated temporary SQLite database
        {
            // Simulates LOGS created by the previous application version.
            await using (SqliteConnection connection = factory.OpenConnection()) // Opens connection to create legacy LOGS table
            {
                await using SqliteCommand command = connection.CreateCommand(); // Creates command to execute legacy schema and seed row
                command.CommandText = """
                    CREATE TABLE LOGS (
                        logID INTEGER PRIMARY KEY AUTOINCREMENT,
                        objectID INTEGER,
                        objectType TEXT NOT NULL,
                        actionType TEXT NOT NULL,
                        description TEXT NOT NULL,
                        timeStamp TEXT NOT NULL
                    );
                    INSERT INTO LOGS (objectID, objectType, actionType, description, timeStamp)
                    VALUES (15, 'DRINKS', 'DrinkUpdated', 'Legacy event', '2026-01-02T10:00:00Z');
                    """;
                await command.ExecuteNonQueryAsync(); // Executes SQL creating legacy LOGS table and row
            }

            DatabaseInitializer initializer = new(factory, new SeedDataFactory()); // Creates initializer to run schema migration
            initializer.Initialize(); // Runs first migration pass
            initializer.Initialize(); // Runs second migration pass to verify idempotency

            LogRepository repository = new(factory);                        // Creates LogRepository backed by migrated database
            IReadOnlyList<LogEntry> logs = await repository.GetAllAsync();  // Loads all log entries after migration
            LogEntry legacy = Assert.Single(                                // Finds the single legacy event row by description
                logs, x => x.Description == "Legacy event");                // Matches description 'Legacy event'
            Assert.Equal(15, legacy.ObjectId);                              // Asserts legacy ObjectId 15 is preserved
            Assert.Null(legacy.EmployeeId);                                 // Asserts legacy entry has null EmployeeId

            await using SqliteConnection verifyConnection = factory.OpenConnection();   // Opens connection for verification queries
            await using SqliteCommand verify = verifyConnection.CreateCommand();        // Creates verification SQL command
            verify.CommandText = "SELECT COUNT(*) FROM LOGS WHERE description = 'Legacy event';"; // Counts legacy event rows in LOGS
            long legacyCount = Convert.ToInt64(await verify.ExecuteScalarAsync());      // Reads legacy row count from database
            Assert.Equal(1L, legacyCount);                                              // Asserts legacy row was not duplicated or lost

            // New data can store an employee independently from the affected object.
            verify.CommandText = "SELECT employeeID FROM EMPLOYEES LIMIT 1;"; // Queries first seeded employee ID
            int actorId = Convert.ToInt32(await verify.ExecuteScalarAsync()); // Reads employee ID to use as new log actor
            Assert.True(actorId > 0); // Asserts valid employee ID exists

            LogEntry next = new("DRINKS", "DrinkUpdated", "New event",  // Creates new log entry with explicit actor employeeId
                objectId: 15, employeeId: actorId);                     // Sets affected objectId 15 and employeeId actorId
            await repository.AddAsync(next);                            // Inserts new log entry via repository
            LogEntry saved = Assert.Single(                             // Finds the single newly added log entry by description
                await repository.GetAllAsync(),                         // Reloads all log entries from repository
                x => x.Description == "New event");                     // Matches description 'New event'
            Assert.Equal(actorId, saved.EmployeeId);                    // Asserts saved EmployeeId matches actorId
            Assert.Equal(15, saved.ObjectId);                           // Asserts saved ObjectId is 15

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Legacy LOGS migrated twice: old history preserved with null EmployeeId and new log stores actor EmployeeId", // Explains what this test checks above the table
                [
                    ("Legacy row count after 2 migrations", legacyCount.ToString(), "1 ('Legacy event' preserved)"), // Records preserved legacy row count
                    ("Legacy entry ObjectId", legacy.ObjectId?.ToString() ?? "null", "15 (preserved)"), // Records legacy ObjectId check
                    ("Legacy entry EmployeeId", legacy.EmployeeId?.ToString() ?? "null", "null (no prior actor)"), // Records legacy null EmployeeId check
                    ("New log entry EmployeeId saved", saved.EmployeeId?.ToString() ?? "null", $"Matches actor ID {actorId}"), // Records new log actor EmployeeId check
                    ("New log entry ObjectId saved", saved.ObjectId?.ToString() ?? "null", "15 (affected object)") // Records new log ObjectId check
                ]));
        });
    }

    private static async Task WithTemporaryDatabaseAsync(           // Creates temporary SQLite database path and deletes files afterward
        Func<SqliteConnectionFactory, Task> test)                   // Test callback receiving SQLite connection factory
    {
        string path = Path.Combine(Path.GetTempPath(),              // Builds temporary SQLite database file path
            $"coffeeloyalty_log_migration_{Guid.NewGuid():N}.db");  // Appends unique GUID file name
        try                                                         // Cleans up pooled connections and temporary DB file after test
        {
            await test(new SqliteConnectionFactory(path));          // Executes test with temporary SQLite factory
        }
        finally                                                     // Runs cleanup regardless of test outcome
        {
            TestDatabasePool.Clear(path);                           // Clears SQLite connection pool for temporary database
            if (File.Exists(path))                                  // Checks whether temporary DB file exists on disk
            {
                File.Delete(path);                                  // Deletes temporary SQLite database file
            }
        }
    }
}