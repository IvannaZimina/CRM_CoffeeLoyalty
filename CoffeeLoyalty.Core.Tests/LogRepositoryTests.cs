// Overview of what is checked in this file:
// 1. Adding a system log entry and preserving a nullable (NULL) objectID in SQLite.
// 2. Adding a related log entry while trimming objectType/actionType and preserving special characters in description.
// 3. Returning logs ordered newest-first from GetAllAsync.
// 4. Filtering by date range inclusively on bounds and supporting legacy ISO timestamp seed entries.
// 5. Filtering by actionType with whitespace trimming and blocking SQL injection input.
// 6. Returning empty collections when querying an empty log repository or non-matching filters.
// 7. Throwing ArgumentOutOfRangeException when startDate is after endDate.
// 8. Storing distinct employeeId and objectId values when referencing an existing employee.
// 9. Rejecting a log entry with a non-existent employeeId via SQLite foreign key constraint.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.LogRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

public class LogRepositoryTests(ITestOutputHelper output) // Defines integration test class for LogRepository with console output helper
{
    private readonly ITestOutputHelper _output = output; // Stores xUnit output helper for printing summary tables

    private static readonly DateTime TestTime =         // Fixed UTC timestamp used across repository tests
        new(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc);    // Initializes 2026-01-02 10:00:00 UTC

    [Fact] // Marks method as an xUnit fact test
    public async Task AddSystemLog_PreservesNullableObjectId() // Verifies system log inserts with NULL objectID and saves all fields
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            LogEntry entry = new(                               // Creates system startup log entry without an objectId
                "System", "LogStartup", "Application started.", // Sets objectType, actionType, and description
                timeStamp: TestTime);                           // Sets fixed UTC timestamp

            int id = await repository.AddAsync(entry);                    // Inserts log entry and captures generated logID
            IReadOnlyList<LogEntry> all = await repository.GetAllAsync(); // Loads all log entries from repository

            Assert.True(id > 0);        // Asserts generated logID is positive
            Assert.Equal(id, entry.Id); // Asserts generated logID was assigned to entry

            LogEntry saved = Assert.Single(all); // Asserts single log entry exists and retrieves it

            Assert.Equal(id, saved.Id);                             // Asserts saved ID matches inserted ID
            Assert.Null(saved.ObjectId);                            // Asserts ObjectId is null on system log
            Assert.Equal("System", saved.ObjectType);               // Asserts ObjectType is System
            Assert.Equal("LogStartup", saved.ActionType);           // Asserts ActionType is LogStartup
            Assert.Equal("Application started.", saved.Description); // Asserts Description matches input
            Assert.Equal(TestTime, saved.TimeStamp);                // Asserts TimeStamp matches input

            await using SqliteConnection connection =               // Opens connection to verify SQL NULL in table column
                factory.OpenConnection();                           // Opens SQLite database connection

            await using SqliteCommand command = connection.CreateCommand(); // Creates verification command

            command.CommandText = """
                SELECT COUNT(*)
                FROM LOGS
                WHERE logID = @id AND objectID IS NULL;
                """; // Queries row where objectID is SQL NULL

            command.Parameters.Add("@id", SqliteType.Integer).Value = id; // Binds inserted logID parameter

            long nullObjectIdRows = Convert.ToInt64(await command.ExecuteScalarAsync()); // Reads count of rows with NULL objectID
            Assert.Equal(1L, nullObjectIdRows); // Asserts row exists with SQL NULL objectID

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "System log inserted: all fields saved and objectID stays NULL in database", // Explains what this test checks above the table
                [
                    ("Generated log ID", id.ToString(), "Positive ID assigned"), // Records generated log ID
                    ("Saved ObjectId property", saved.ObjectId?.ToString() ?? "null", "null (no target object)"), // Records saved ObjectId property
                    ("SQL rows with objectID IS NULL", nullObjectIdRows.ToString(), "1 (SQL NULL confirmed)"), // Records SQL NULL check
                    ("Saved ObjectType and ActionType", $"{saved.ObjectType} / {saved.ActionType}", "System / LogStartup"), // Records saved type and action
                    ("Saved description", saved.Description, "Application started.") // Records saved description
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task AddRelatedLog_PreservesObjectIdAndSpecialCharacters() // Verifies trimming of type/action and preservation of objectId and apostrophes
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            LogEntry entry = new(               // Creates log entry with padded type/action and apostrophe in description
                " PURCHASES ",                  // Padded objectType to verify trimming
                " LogPurchase ",                // Padded actionType to verify trimming
                "O'Brien's order completed.",   // Description containing apostrophes
                objectId: 25,                   // Associated purchase ID
                timeStamp: TestTime);           // Fixed UTC timestamp

            int id = await repository.AddAsync(entry);  // Inserts related log entry and captures ID
            IReadOnlyList<LogEntry> saved =             // Queries saved entries by trimmed actionType
                await repository.GetByActionTypeAsync("LogPurchase"); // Calls GetByActionTypeAsync for LogPurchase

            LogEntry log = Assert.Single(saved); // Asserts single matching log entry was returned

            Assert.Equal(id, log.Id);                       // Asserts returned ID matches inserted ID
            Assert.Equal(25, log.ObjectId);                 // Asserts ObjectId 25 was preserved
            Assert.Equal("PURCHASES", log.ObjectType);      // Asserts ObjectType was trimmed to PURCHASES
            Assert.Equal("LogPurchase", log.ActionType);    // Asserts ActionType was trimmed to LogPurchase
            Assert.Equal(                                   // Asserts description with apostrophes was preserved intact
                "O'Brien's order completed.",               // Expected description text
                log.Description);                           // Actual saved description text

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Related log with special characters: ObjectId 25 and apostrophes preserved, type/action trimmed", // Explains what this test checks above the table
                [
                    ("Trimmed ObjectType", log.ObjectType, "PURCHASES (from ' PURCHASES ')"), // Records trimmed ObjectType
                    ("Trimmed ActionType", log.ActionType, "LogPurchase (from ' LogPurchase ')"), // Records trimmed ActionType
                    ("Saved ObjectId", log.ObjectId?.ToString() ?? "null", "25 (preserved)"), // Records saved ObjectId
                    ("Saved description text", log.Description, "O'Brien's order completed.") // Records saved description
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task GetAll_ReturnsNewestLogsFirst() // Verifies GetAllAsync orders log entries from newest to oldest timestamp
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            int oldest = await repository.AddAsync( // Inserts log entry 10 minutes earlier
                new LogEntry("System", "LogFirst", "First", // Creates oldest log entry
                    timeStamp: TestTime.AddMinutes(-10))); // Sets timestamp 10 minutes before TestTime

            int newest = await repository.AddAsync( // Inserts log entry 10 minutes later
                new LogEntry("System", "LogLast", "Last", // Creates newest log entry
                    timeStamp: TestTime.AddMinutes(10))); // Sets timestamp 10 minutes after TestTime

            int middle = await repository.AddAsync( // Inserts log entry at TestTime
                new LogEntry("System", "LogMiddle", "Middle", // Creates middle log entry
                    timeStamp: TestTime)); // Sets timestamp at TestTime

            IReadOnlyList<LogEntry> all = await repository.GetAllAsync(); // Loads all logs from repository
            int[] actualOrder = all.Select(log => log.Id).ToArray(); // Extracts actual returned ID order

            Assert.Equal( // Asserts returned IDs are ordered newest, middle, oldest
                new[] { newest, middle, oldest }, // Expected descending timestamp order
                actualOrder); // Actual returned ID array

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "GetAllAsync ordering: logs returned newest first (newest -> middle -> oldest)", // Explains what this test checks above the table
                [
                    ("Inserted IDs (oldest, newest, middle)", $"{oldest}, {newest}, {middle}", "3 entries inserted"), // Records inserted IDs
                    ("Expected ID order (newest first)", $"{newest}, {middle}, {oldest}", "Descending by timestamp"), // Records expected order
                    ("Actual ID order returned by GetAllAsync", string.Join(", ", actualOrder), (actualOrder.SequenceEqual([newest, middle, oldest])).ToString() + " (order matched)") // Records actual returned order
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task GetByDateRange_IncludesBoundsAndLegacySeedFormat() // Verifies inclusive range bounds and matching of ISO legacy timestamp rows
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            await repository.AddAsync( // Inserts log entry before range start
                new LogEntry("System", "LogBefore", "Before", // Creates out-of-range earlier log
                    timeStamp: TestTime.AddMinutes(-1))); // Sets timestamp 1 minute before TestTime

            int atStart = await repository.AddAsync( // Inserts log entry at exact range start
                new LogEntry("System", "LogStart", "Start", // Creates boundary start log
                    timeStamp: TestTime)); // Sets timestamp equal to TestTime

            int atEnd = await repository.AddAsync( // Inserts log entry at exact range end
                new LogEntry("System", "LogEnd", "End", // Creates boundary end log
                    timeStamp: TestTime.AddMinutes(1))); // Sets timestamp 1 minute after TestTime

            await repository.AddAsync( // Inserts log entry after range end
                new LogEntry("System", "LogAfter", "After", // Creates out-of-range later log
                    timeStamp: TestTime.AddMinutes(2))); // Sets timestamp 2 minutes after TestTime

            // Simulates an existing log written by SeedDataFactory.
            await using (SqliteConnection connection = // Opens connection to insert legacy timestamp row
                factory.OpenConnection()) // Opens SQLite database connection
            {
                await using SqliteCommand command = // Creates command for legacy seed insert
                    connection.CreateCommand(); // Instantiates SQLite command

                command.CommandText = """
                    INSERT INTO LOGS (
                        objectID, objectType, actionType,
                        description, timeStamp
                    )
                    VALUES (
                        NULL, 'System', 'LogStartup',
                        'Legacy seed', '2026-01-02T10:00:00Z'
                    );
                    """; // Inserts log with ISO-8601 timestamp matching TestTime

                await command.ExecuteNonQueryAsync(); // Executes legacy row insert
            }

            IReadOnlyList<LogEntry> result = // Queries logs within [TestTime, TestTime + 1m]
                await repository.GetByDateRangeAsync( // Calls GetByDateRangeAsync with inclusive bounds
                    TestTime, // Start of range
                    TestTime.AddMinutes(1)); // End of range

            Assert.Equal(3, result.Count); // Asserts 3 matching logs are returned (start, end, legacy seed)
            Assert.Contains(result, log => log.Id == atStart); // Asserts start-bound entry is included
            Assert.Contains(result, log => log.Id == atEnd); // Asserts end-bound entry is included
            Assert.Contains(result, // Asserts legacy ISO timestamp entry is included
                log => log.Description == "Legacy seed"); // Matches legacy seed description

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Date range query [TestTime, TestTime+1m]: boundary logs and legacy ISO timestamp included, out-of-range excluded", // Explains what this test checks above the table
                [
                    ("Query window", "TestTime .. TestTime + 1m", "Inclusive bounds"), // Records date range filter
                    ("Matching logs returned", result.Count.ToString(), "3 (atStart, atEnd, Legacy seed)"), // Records returned count
                    ("Start & end bound logs included", $"{result.Any(l => l.Id == atStart)} / {result.Any(l => l.Id == atEnd)}", "True / True"), // Records boundary inclusion
                    ("Legacy ISO seed entry included", result.Any(l => l.Description == "Legacy seed").ToString(), "True ('Legacy seed' matched)") // Records legacy format match
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task GetByActionType_ReturnsOnlyMatchingEvents() // Verifies exact trimmed actionType matching and SQL injection safety
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            int purchaseId = await repository.AddAsync( // Inserts target LogPurchase event
                new LogEntry("PURCHASES", "LogPurchase", "Purchase", // Creates LogPurchase log entry
                    timeStamp: TestTime)); // Sets fixed UTC timestamp

            await repository.AddAsync( // Inserts unrelated ErrorLogin event
                new LogEntry("System", "ErrorLogin", "Login failed", // Creates ErrorLogin log entry
                    timeStamp: TestTime)); // Sets fixed UTC timestamp

            await repository.AddAsync( // Inserts similar-prefixed LogPurchaseFailed event
                new LogEntry("PURCHASES", "LogPurchaseFailed", "Failed", // Creates LogPurchaseFailed log entry
                    timeStamp: TestTime)); // Sets fixed UTC timestamp

            IReadOnlyList<LogEntry> result = // Queries by padded actionType " LogPurchase "
                await repository.GetByActionTypeAsync(" LogPurchase "); // Calls GetByActionTypeAsync with padded filter

            LogEntry saved = Assert.Single(result); // Asserts only one exact match is returned

            Assert.Equal(purchaseId, saved.Id); // Asserts returned log matches inserted LogPurchase ID

            IReadOnlyList<LogEntry> injectionResult = await repository.GetByActionTypeAsync( // Tests SQL injection string as actionType filter
                "LogPurchase' OR 1=1 --"); // Passes SQL injection payload
            Assert.Empty(injectionResult); // Asserts injection payload returns no rows

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Filter by actionType: exact match returned for ' LogPurchase ', SQL injection string returns empty", // Explains what this test checks above the table
                [
                    ("Filter input with spaces", "' LogPurchase '", "Matched ID " + purchaseId + " only"), // Records trimmed filter result
                    ("Returned matching logs count", result.Count.ToString(), "1 (LogPurchaseFailed excluded)"), // Records exact match count
                    ("SQL injection payload result count", injectionResult.Count.ToString(), "0 (parameterized query safe)") // Records injection test result
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task EmptyQueries_ReturnEmptyCollections() // Verifies repository queries return empty collections when no matching logs exist
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            IReadOnlyList<LogEntry> allEmpty = await repository.GetAllAsync(); // Queries GetAllAsync on empty table
            IReadOnlyList<LogEntry> byMissingAction = await repository.GetByActionTypeAsync( // Queries non-existent actionType
                "NotFound"); // Passes non-existent actionType
            IReadOnlyList<LogEntry> byWhitespaceAction = await repository.GetByActionTypeAsync( // Queries whitespace-only actionType
                " "); // Passes blank string filter
            IReadOnlyList<LogEntry> byEmptyRange = await repository.GetByDateRangeAsync( // Queries date range with no matching entries
                TestTime.AddDays(-1), // Range start
                TestTime.AddDays(1)); // Range end

            Assert.Empty(allEmpty); // Asserts GetAllAsync returns empty collection
            Assert.Empty(byMissingAction); // Asserts missing actionType returns empty collection
            Assert.Empty(byWhitespaceAction); // Asserts whitespace actionType returns empty collection
            Assert.Empty(byEmptyRange); // Asserts empty date range returns empty collection

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Empty and non-matching queries: GetAllAsync, GetByActionTypeAsync, and GetByDateRangeAsync return empty lists", // Explains what this test checks above the table
                [
                    ("GetAllAsync on empty table", allEmpty.Count.ToString(), "0 items (empty)"), // Records empty GetAllAsync count
                    ("GetByActionTypeAsync('NotFound')", byMissingAction.Count.ToString(), "0 items (empty)"), // Records missing actionType count
                    ("GetByActionTypeAsync(' ')", byWhitespaceAction.Count.ToString(), "0 items (empty)"), // Records blank actionType count
                    ("GetByDateRangeAsync with no matches", byEmptyRange.Count.ToString(), "0 items (empty)") // Records empty date range count
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task InvalidDateRange_IsRejected() // Verifies GetByDateRangeAsync throws ArgumentOutOfRangeException when start > end
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            ArgumentOutOfRangeException exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>( // Asserts inverted date range throws ArgumentOutOfRangeException
                () => repository.GetByDateRangeAsync( // Calls GetByDateRangeAsync with startDate after endDate
                    TestTime.AddDays(1), // Invalid startDate later than endDate
                    TestTime)); // Earlier endDate

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Invalid date range (startDate > endDate): GetByDateRangeAsync rejects range with ArgumentOutOfRangeException", // Explains what this test checks above the table
                [
                    ("Start date passed", TestTime.AddDays(1).ToString("u"), "Later than end date"), // Records invalid start date
                    ("End date passed", TestTime.ToString("u"), "Earlier than start date"), // Records end date
                    ("Exception thrown", exception.GetType().Name, "ArgumentOutOfRangeException") // Records thrown exception type
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task AddLog_PreservesDifferentEmployeeAndObjectIds() // Verifies log stores separate actor employeeId and target objectId
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            await using (SqliteConnection connection = factory.OpenConnection()) // Opens connection to seed employee ID 2
            {
                await using SqliteCommand command = connection.CreateCommand(); // Creates command to insert test employee
                command.CommandText = """
                    INSERT INTO EMPLOYEES (employeeID, employeeName, employeeRole, employeePassword, isActive)
                    VALUES (2, 'Test manager', 'Manager', 'test-only-hash', 1);
                    """; // Inserts employee with ID 2
                await command.ExecuteNonQueryAsync(); // Executes employee insert
            }

            LogEntry entry = new("DRINKS", "DrinkUpdated", "Updated drink.", // Creates log entry with distinct employeeId and objectId
                objectId: 15, timeStamp: TestTime, employeeId: 2); // Sets objectId 15 and employeeId 2

            int id = await repository.AddAsync(entry); // Inserts log entry and captures ID
            LogEntry saved = Assert.Single(await repository.GetAllAsync()); // Loads and asserts single saved log entry

            Assert.Equal(id, saved.Id); // Asserts saved ID matches inserted ID
            Assert.Equal(2, saved.EmployeeId); // Asserts EmployeeId 2 was saved independently
            Assert.Equal(15, saved.ObjectId); // Asserts ObjectId 15 was saved independently
            int? byActionEmployeeId = Assert.Single(await repository.GetByActionTypeAsync("DrinkUpdated")).EmployeeId; // Reads EmployeeId via GetByActionTypeAsync
            Assert.Equal(2, byActionEmployeeId); // Asserts EmployeeId 2 is returned by action lookup

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Distinct actor and object IDs: employeeId (2) and objectId (15) saved independently without conflict", // Explains what this test checks above the table
                [
                    ("Saved log ID", saved.Id.ToString(), $"Matches inserted ID {id}"), // Records saved log ID
                    ("Saved EmployeeId (actor)", saved.EmployeeId?.ToString() ?? "null", "2 (Test manager)"), // Records saved EmployeeId
                    ("Saved ObjectId (target drink)", saved.ObjectId?.ToString() ?? "null", "15 (drink ID)"), // Records saved ObjectId
                    ("EmployeeId from GetByActionTypeAsync", byActionEmployeeId?.ToString() ?? "null", "2 (preserved)") // Records action-lookup EmployeeId
                ]));
        });
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task AddLog_WithUnknownEmployee_FailsForeignKeyConstraint() // Verifies inserting log with non-existent employeeId fails foreign key check
    {
        await WithDatabaseAsync(async (repository, factory) => // Runs test against an isolated temporary SQLite database
        {
            LogEntry entry = new("System", "LogTest", "Invalid actor", // Creates log entry referencing non-existent employee ID 999999
                timeStamp: TestTime, employeeId: 999999); // Sets invalid foreign key employeeId

            SqliteException error = await Assert.ThrowsAsync<SqliteException>( // Asserts AddAsync fails with SqliteException on FK violation
                () => repository.AddAsync(entry)); // Attempts to insert log with unknown employeeId

            Assert.Equal(19, error.SqliteErrorCode); // Asserts SQLite constraint error code 19
            IReadOnlyList<LogEntry> remainingLogs = await repository.GetAllAsync(); // Loads logs to confirm nothing was saved
            Assert.Empty(remainingLogs); // Asserts no log row was inserted

            _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
                "Unknown employeeId (999999): foreign key constraint rejects insert with SQLite error 19", // Explains what this test checks above the table
                [
                    ("Invalid employeeId attempted", "999999", "Does not exist in EMPLOYEES"), // Records invalid employeeId
                    ("Exception thrown", error.GetType().Name, "SqliteException"), // Records thrown exception type
                    ("SQLite error code returned", error.SqliteErrorCode.ToString(), "19 (FK constraint failed)"), // Records SQLite error code
                    ("Logs stored in database", remainingLogs.Count.ToString(), "0 (insert rejected)") // Records stored log count
                ]));
        });
    }

    // Creates an isolated SQLite database with the real employee and log schemas.
    private static async Task WithDatabaseAsync( // Creates temporary SQLite database with EmployeesSchema.sql and LogsSchema.sql
        Func<LogRepository, SqliteConnectionFactory, Task> test) // Test delegate receiving LogRepository and connection factory
    {
        string databasePath = Path.Combine( // Builds unique temporary SQLite database path
            Path.GetTempPath(), // Uses OS temporary directory
            $"coffeeloyalty_log_{Guid.NewGuid():N}.db"); // Generates unique file name

        try // Ensures connection pool and temporary database file are cleaned up
        {
            SqliteConnectionFactory factory = new(databasePath); // Creates SQLite connection factory for temporary database

            await using (SqliteConnection connection = // Opens connection to apply embedded SQL schemas
                factory.OpenConnection()) // Opens SQLite connection
            {
                foreach (string schemaName in new[] { "EmployeesSchema.sql", "LogsSchema.sql" }) // Iterates over required schema scripts
                {
                    await using Stream schemaStream = // Loads embedded schema SQL resource stream
                        typeof(DatabaseInitializer).Assembly // Gets assembly containing embedded SQL resources
                            .GetManifestResourceStream( // Resolves embedded resource by full name
                                $"CoffeeLoyalty.Core.data.schemas.{schemaName}") // Builds resource path for schema file
                        ?? throw new InvalidOperationException(); // Throws if embedded resource cannot be found

                    using StreamReader reader = new(schemaStream); // Creates reader for schema SQL stream

                    await using SqliteCommand command = // Creates command to run schema SQL
                        connection.CreateCommand(); // Instantiates command on connection

                    command.CommandText = await reader.ReadToEndAsync(); // Assigns schema SQL script text
                    await command.ExecuteNonQueryAsync(); // Executes schema SQL against SQLite database
                }
            }

            LogRepository repository = new(factory); // Instantiates LogRepository backed by temporary database

            await test(repository, factory); // Executes test body with repository and factory
        }
        finally // Runs cleanup regardless of test outcome
        {
            TestDatabasePool.Clear(databasePath); // Clears pooled SQLite connections for temporary DB

            if (File.Exists(databasePath)) // Checks whether temporary database file exists
            {
                File.Delete(databasePath); // Deletes temporary SQLite file from disk
            }
        }
    }
}