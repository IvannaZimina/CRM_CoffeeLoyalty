// Overview of what is checked in this file:
// 1. Adding a system log with nullable object and employee IDs and preserving all fields.
// 2. Adding a related log with trimmed type/action and special characters in the description.
// 3. Returning log entries newest-first.
// 4. Filtering by inclusive date bounds, including legacy ISO timestamp formats.
// 5. Filtering by exact action type, trimming spaces, and treating SQL-like input as data.
// 6. Returning empty collections for missing, empty, and whitespace filters.
// 7. Rejecting invalid date ranges.
// 8. Storing distinct employee and affected object IDs.
// 9. Rejecting an unknown employee through the SQLite foreign key constraint.
// 10. Generating new IDs independently of caller-supplied IDs.
// 11. Ordering mixed timestamp formats and time zone offsets by instant, with ID tie-breaking.
// 12. Preserving local date range boundaries when querying UTC log entries.
//
// Command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.LogRepositoryTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.Core.Validation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for LogRepository using the EF Core SQLite schema.
public class LogRepositoryTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    private static readonly DateTime TestTime =
        new(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc);

    // ==========================================
    // CREATE AND READ (Audit data and generated IDs)
    // ==========================================

    [Fact]
    public async Task AddSystemLog_PreservesNullableObjectId()
    {
        await WithDatabaseAsync(async (repository, factory) =>
        {
            LogEntry entry = new("System", "LogStartup", "Application started.",
                timeStamp: TestTime);

            int id = await repository.AddAsync(entry);
            LogEntry saved = Assert.Single(await repository.GetAllAsync());

            Assert.True(id > 0);
            Assert.Equal(id, entry.Id);
            Assert.Equal(id, saved.Id);
            Assert.Null(saved.ObjectId);
            Assert.Null(saved.EmployeeId);
            Assert.Null(saved.CurrentEmployeeRole);
            Assert.Equal("System", saved.ObjectType);
            Assert.Equal("LogStartup", saved.ActionType);
            Assert.Equal("Application started.", saved.Description);
            Assert.Equal(TestTime, saved.TimeStamp);
            Assert.Equal(DateTimeKind.Utc, saved.TimeStamp.Kind);

            // Verify that both optional references are NULL in the actual table.
            await using var context = factory.CreateDbContext();
            int nullReferenceRows = await context.Logs.CountAsync(log =>
                log.Id == id && log.ObjectId == null && log.EmployeeId == null);
            Assert.Equal(1, nullReferenceRows);

            _output.WriteLine(TestReportTableBuilder.Build("System Log Insert Check",
            [
                ("Generated log ID", id.ToString(), "CREATED OK"),
                ("Object ID / Employee ID", $"{saved.ObjectId?.ToString() ?? "null"} / {saved.EmployeeId?.ToString() ?? "null"}", "NULL REFERENCES OK"),
                ("Rows with NULL references", nullReferenceRows.ToString(), "1 EXPECTED"),
                ("Object type / Action", $"{saved.ObjectType} / {saved.ActionType}", "MATCHED OK"),
                ("Description", saved.Description, "MATCHED OK"),
                ("Timestamp", saved.TimeStamp.ToString("O"), "UTC PRESERVED")
            ]));
        });
    }

    [Fact]
    public async Task AddRelatedLog_PreservesObjectIdAndSpecialCharacters()
    {
        await WithDatabaseAsync(async (repository, _) =>
        {
            LogEntry entry = new(" PURCHASES ", " LogPurchase ", "O'Brien's order completed.",
                objectId: 25, timeStamp: TestTime);

            int id = await repository.AddAsync(entry);
            LogEntry saved = Assert.Single(await repository.GetByActionTypeAsync("LogPurchase"));

            Assert.Equal(id, saved.Id);
            Assert.Equal(25, saved.ObjectId);
            Assert.Equal("PURCHASES", saved.ObjectType);
            Assert.Equal("LogPurchase", saved.ActionType);
            Assert.Equal("O'Brien's order completed.", saved.Description);

            _output.WriteLine(TestReportTableBuilder.Build("Related Log And Special Characters Check",
            [
                ("Object type", saved.ObjectType, "TRIMMED OK"),
                ("Action type", saved.ActionType, "TRIMMED OK"),
                ("Object ID", saved.ObjectId?.ToString() ?? "null", "25 PRESERVED"),
                ("Description", saved.Description, "APOSTROPHE PRESERVED")
            ]));
        });
    }

    [Fact]
    public async Task AddLog_GeneratesNewIdInsteadOfCallerSuppliedId()
    {
        await WithDatabaseAsync(async (repository, _) =>
        {
            const int suppliedId = 999;
            LogEntry first = new("System", "LogTest", "First", timeStamp: TestTime)
            { Id = suppliedId };
            LogEntry second = new("System", "LogTest", "Second", timeStamp: TestTime)
            { Id = suppliedId };

            int firstId = await repository.AddAsync(first);
            int secondId = await repository.AddAsync(second);
            IReadOnlyList<LogEntry> saved = await repository.GetAllAsync();

            Assert.True(firstId > 0);
            Assert.True(secondId > firstId);
            Assert.NotEqual(suppliedId, firstId);
            Assert.NotEqual(suppliedId, secondId);
            Assert.Equal(firstId, first.Id);
            Assert.Equal(secondId, second.Id);
            Assert.Equal(new[] { secondId, firstId }, saved.Select(log => log.Id).ToArray());

            _output.WriteLine(TestReportTableBuilder.Build("Log Generated ID Check",
            [
                ("Caller-supplied ID", suppliedId.ToString(), "IGNORED OK"),
                ("Generated first ID", first.Id.ToString(), "CREATED OK"),
                ("Generated second ID", second.Id.ToString(), "CREATED OK"),
                ("Returned IDs", string.Join(", ", saved.Select(log => log.Id)), "NEWEST ID FIRST")
            ]));
        });
    }

    // ==========================================
    // SORTING AND DATE FILTERS (Chronological order)
    // ==========================================

    [Fact]
    public async Task GetAll_ReturnsNewestLogsFirst()
    {
        await WithDatabaseAsync(async (repository, _) =>
        {
            int oldest = await repository.AddAsync(
                new LogEntry("System", "LogFirst", "First", timeStamp: TestTime.AddMinutes(-10)));
            int newest = await repository.AddAsync(
                new LogEntry("System", "LogLast", "Last", timeStamp: TestTime.AddMinutes(10)));
            int middle = await repository.AddAsync(
                new LogEntry("System", "LogMiddle", "Middle", timeStamp: TestTime));

            int[] actual = (await repository.GetAllAsync()).Select(log => log.Id).ToArray();
            int[] expected = [newest, middle, oldest];

            Assert.Equal(expected, actual);

            _output.WriteLine(TestReportTableBuilder.Build("Log Chronological Order Check",
            [
                ("Inserted IDs", $"{oldest}, {newest}, {middle}", "3 INSERTED"),
                ("Expected ID order", string.Join(", ", expected), "NEWEST FIRST"),
                ("Actual ID order", string.Join(", ", actual), "ORDER MATCHED")
            ]));
        });
    }

    [Fact]
    public async Task GetByDateRange_IncludesBoundsAndLegacySeedFormat()
    {
        await WithDatabaseAsync(async (repository, factory) =>
        {
            await repository.AddAsync(
                new LogEntry("System", "LogBefore", "Before", timeStamp: TestTime.AddMinutes(-1)));
            int startId = await repository.AddAsync(
                new LogEntry("System", "LogStart", "Start", timeStamp: TestTime));
            int endId = await repository.AddAsync(
                new LogEntry("System", "LogEnd", "End", timeStamp: TestTime.AddMinutes(1)));
            await repository.AddAsync(
                new LogEntry("System", "LogAfter", "After", timeStamp: TestTime.AddMinutes(2)));

            // Insert a historical seed timestamp exactly as stored by the original implementation.
            await InsertHistoricalLogAsync(factory, "Legacy seed", "2026-01-02T10:00:00Z");

            IReadOnlyList<LogEntry> result =
                await repository.GetByDateRangeAsync(TestTime, TestTime.AddMinutes(1));

            Assert.Equal(3, result.Count);
            Assert.Contains(result, log => log.Id == startId);
            Assert.Contains(result, log => log.Id == endId);
            LogEntry legacy = Assert.Single(result, log => log.Description == "Legacy seed");
            Assert.Equal(TestTime, legacy.TimeStamp);
            Assert.Equal(new[] { endId, legacy.Id, startId }, result.Select(log => log.Id).ToArray());

            _output.WriteLine(TestReportTableBuilder.Build("Inclusive Log Date Range Check",
            [
                ("Range start", TestTime.ToString("O"), "INCLUSIVE"),
                ("Range end", TestTime.AddMinutes(1).ToString("O"), "INCLUSIVE"),
                ("Matching logs", result.Count.ToString(), "3 EXPECTED"),
                ("Start / End included", $"{result.Any(log => log.Id == startId)} / {result.Any(log => log.Id == endId)}", "TRUE / TRUE"),
                ("Legacy timestamp", legacy.TimeStamp.ToString("O"), "MATCHED OK"),
                ("Returned IDs", string.Join(", ", result.Select(log => log.Id)), "ORDER MATCHED")
            ]));
        });
    }

    [Fact]
    public async Task MixedTimestampFormats_SortAndFilterByInstantWithIdTieBreaker()
    {
        await WithDatabaseAsync(async (repository, factory) =>
        {
            // An earlier instant can have a lexically greater timestamp string.
            await InsertHistoricalLogAsync(factory, "Earlier", "2026-01-02T14:59:59+05:00");

            int utcId = await repository.AddAsync(
                new LogEntry("System", "LogTest", "UTC", timeStamp: TestTime));

            await InsertHistoricalLogAsync(factory, "Same instant", "2026-01-02T09:00:00-01:00");
            await InsertHistoricalLogAsync(factory, "Later", "2026-01-02T09:00:01-01:00");

            IReadOnlyList<LogEntry> all = await repository.GetAllAsync();
            IReadOnlyList<LogEntry> action = await repository.GetByActionTypeAsync("LogTest");
            IReadOnlyList<LogEntry> exactRange = await repository.GetByDateRangeAsync(TestTime, TestTime);

            string[] expected = ["Later", "Same instant", "UTC", "Earlier"];
            Assert.Equal(expected, all.Select(log => log.Description).ToArray());
            Assert.Equal(expected, action.Select(log => log.Description).ToArray());
            Assert.Equal(new[] { "Same instant", "UTC" }, exactRange.Select(log => log.Description).ToArray());
            Assert.True(exactRange[0].Id > utcId);
            Assert.All(exactRange, log => Assert.Equal(TestTime, log.TimeStamp.ToUniversalTime()));

            _output.WriteLine(TestReportTableBuilder.Build("Mixed Timestamp And Tie-Breaker Check",
            [
                ("All-log order", string.Join(" > ", all.Select(log => log.Description)), "CHRONOLOGICAL OK"),
                ("Action-filter order", string.Join(" > ", action.Select(log => log.Description)), "ORDER MATCHED"),
                ("Exact instant matches", exactRange.Count.ToString(), "2 EXPECTED"),
                ("Same-instant IDs", string.Join(", ", exactRange.Select(log => log.Id)), "DESCENDING ID OK")
            ]));
        });
    }

    [Fact]
    public async Task GetByDateRange_PreservesLocalBoundaryOffsets()
    {
        await WithDatabaseAsync(async (repository, _) =>
        {
            await repository.AddAsync(
                new LogEntry("System", "LogTest", "Before", timeStamp: TestTime.AddSeconds(-1)));
            int matchingId = await repository.AddAsync(
                new LogEntry("System", "LogTest", "Match", timeStamp: TestTime));
            await repository.AddAsync(
                new LogEntry("System", "LogTest", "After", timeStamp: TestTime.AddSeconds(1)));

            DateTime localBoundary = TestTime.ToLocalTime();
            IReadOnlyList<LogEntry> result =
                await repository.GetByDateRangeAsync(localBoundary, localBoundary);
            LogEntry match = Assert.Single(result);

            Assert.Equal(matchingId, match.Id);
            Assert.Equal(TestTime, match.TimeStamp);

            _output.WriteLine(TestReportTableBuilder.Build("Local Date Boundary Check",
            [
                ("UTC log time", TestTime.ToString("O"), "STORED UTC"),
                ("Local filter time", localBoundary.ToString("O"), "SAME INSTANT"),
                ("Matching log ID", match.Id.ToString(), $"EXPECTED {matchingId}"),
                ("Matching logs", result.Count.ToString(), "1 EXPECTED")
            ]));
        });
    }

    [Fact]
    public async Task InvalidDateRange_IsRejected()
    {
        await WithDatabaseAsync(async (repository, _) =>
        {
            ArgumentOutOfRangeException error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => repository.GetByDateRangeAsync(TestTime.AddDays(1), TestTime));
            Assert.Equal("endDate", error.ParamName);

            _output.WriteLine(TestReportTableBuilder.Build("Invalid Log Date Range Check",
            [
                ("Range start", TestTime.AddDays(1).ToString("O"), "AFTER END"),
                ("Range end", TestTime.ToString("O"), "BEFORE START"),
                ("Exception", error.GetType().Name, "REJECTED OK"),
                ("Parameter name", error.ParamName ?? "null", "endDate EXPECTED")
            ]));
        });
    }

    // ==========================================
    // ACTION FILTERS (Exact matching and empty results)
    // ==========================================

    [Fact]
    public async Task GetByActionType_ReturnsOnlyMatchingEvents()
    {
        await WithDatabaseAsync(async (repository, _) =>
        {
            int id = await repository.AddAsync(
                new LogEntry("PURCHASES", "LogPurchase", "Purchase", timeStamp: TestTime));
            await repository.AddAsync(
                new LogEntry("System", "ErrorLogin", "Login failed", timeStamp: TestTime));
            await repository.AddAsync(
                new LogEntry("PURCHASES", "LogPurchaseFailed", "Failed", timeStamp: TestTime));

            IReadOnlyList<LogEntry> exact = await repository.GetByActionTypeAsync(" LogPurchase ");
            IReadOnlyList<LogEntry> differentCase = await repository.GetByActionTypeAsync("logpurchase");
            IReadOnlyList<LogEntry> sqlLikeInput =
                await repository.GetByActionTypeAsync("LogPurchase' OR 1=1 --");

            Assert.Equal(id, Assert.Single(exact).Id);
            Assert.Empty(differentCase);
            Assert.Empty(sqlLikeInput);
            Assert.Equal(3, (await repository.GetAllAsync()).Count);

            _output.WriteLine(TestReportTableBuilder.Build("Log Action Type Filter Check",
            [
                ("Trimmed filter", "' LogPurchase '", $"MATCHED ID {id}"),
                ("Exact matches", exact.Count.ToString(), "1 EXPECTED"),
                ("Different-case matches", differentCase.Count.ToString(), "0 EXPECTED"),
                ("SQL-like input matches", sqlLikeInput.Count.ToString(), "0, TREATED AS DATA")
            ]));
        });
    }

    [Fact]
    public async Task EmptyQueries_ReturnEmptyCollections()
    {
        await WithDatabaseAsync(async (repository, _) =>
        {
            IReadOnlyList<LogEntry> all = await repository.GetAllAsync();
            IReadOnlyList<LogEntry> missing = await repository.GetByActionTypeAsync("NotFound");
            IReadOnlyList<LogEntry> blank = await repository.GetByActionTypeAsync(" ");
            IReadOnlyList<LogEntry> range =
                await repository.GetByDateRangeAsync(TestTime.AddDays(-1), TestTime.AddDays(1));

            Assert.Empty(all);
            Assert.Empty(missing);
            Assert.Empty(blank);
            Assert.Empty(range);

            _output.WriteLine(TestReportTableBuilder.Build("Empty Log Queries Check",
            [
                ("All logs", all.Count.ToString(), "EMPTY OK"),
                ("Missing action", missing.Count.ToString(), "EMPTY OK"),
                ("Whitespace action", blank.Count.ToString(), "EMPTY OK"),
                ("Date range", range.Count.ToString(), "EMPTY OK")
            ]));
        });
    }

    // ==========================================
    // AUDIT REFERENCES (Actor and affected object)
    // ==========================================

    [Fact]
    public async Task AddLog_PreservesDifferentEmployeeAndObjectIds()
    {
        await WithDatabaseAsync(async (repository, factory) =>
        {
            // Create an actual employee through the EF Core model before writing the audit entry.
            await using var context = factory.CreateDbContext();
            Employee employee = new("Test manager", UserRole.Manager,
                PasswordHasher.HashPassword("Test-only-password"));
            context.Employees.Add(employee);
            await context.SaveChangesAsync();

            const int objectId = 15;
            Assert.NotEqual(objectId, employee.Id);

            LogEntry entry = new("DRINKS", "DrinkUpdated", "Updated drink.",
                objectId: objectId, timeStamp: TestTime, employeeId: employee.Id);

            int id = await repository.AddAsync(entry);
            LogEntry saved = Assert.Single(await repository.GetAllAsync());
            LogEntry filtered = Assert.Single(await repository.GetByActionTypeAsync("DrinkUpdated"));

            Assert.Equal(id, saved.Id);
            Assert.Equal(employee.Id, saved.EmployeeId);
            Assert.Equal(objectId, saved.ObjectId);
            Assert.Equal(employee.Id, filtered.EmployeeId);
            Assert.Equal(UserRole.Manager, saved.CurrentEmployeeRole);
            Assert.Equal(UserRole.Manager, filtered.CurrentEmployeeRole);
            var dated = Assert.Single(await repository.GetByDateRangeAsync(TestTime, TestTime));
            Assert.Equal(UserRole.Manager, dated.CurrentEmployeeRole);
            Assert.Equal(objectId, filtered.ObjectId);

            _output.WriteLine(TestReportTableBuilder.Build("Distinct Log References Check",
            [
                ("Generated log ID", saved.Id.ToString(), "CREATED OK"),
                ("Employee ID (actor)", saved.EmployeeId?.ToString() ?? "null", $"MATCHES {employee.Id}"),
                ("Object ID (target)", saved.ObjectId?.ToString() ?? "null", $"MATCHES {objectId}"),
                ("Actor ID from action filter", filtered.EmployeeId?.ToString() ?? "null", "PRESERVED OK")
            ]));
        });
    }

    [Fact]
    public async Task AddLog_WithUnknownEmployee_FailsForeignKeyConstraint()
    {
        await WithDatabaseAsync(async (repository, _) =>
        {
            LogEntry entry = new("System", "LogTest", "Invalid actor",
                timeStamp: TestTime, employeeId: 999999)
            { Id = 123 };

            // EF Core wraps the underlying SQLite constraint exception.
            DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(
                () => repository.AddAsync(entry));
            SqliteException sqlite = Assert.IsType<SqliteException>(error.InnerException);

            Assert.Equal(19, sqlite.SqliteErrorCode);
            Assert.Equal(787, sqlite.SqliteExtendedErrorCode);
            Assert.Equal(123, entry.Id);
            IReadOnlyList<LogEntry> remaining = await repository.GetAllAsync();
            Assert.Empty(remaining);

            _output.WriteLine(TestReportTableBuilder.Build("Log Employee Foreign Key Check",
            [
                ("Unknown employee ID", "999999", "REJECTED OK"),
                ("Exception", error.GetType().Name, "DbUpdateException EXPECTED"),
                ("SQLite error code", sqlite.SqliteErrorCode.ToString(), "19, CONSTRAINT OK"),
                ("SQLite extended code", sqlite.SqliteExtendedErrorCode.ToString(), "787, FK OK"),
                ("Caller ID after failure", entry.Id.ToString(), "123 UNCHANGED"),
                ("Remaining logs", remaining.Count.ToString(), "0 EXPECTED")
            ]));
        });
    }

    // ==========================================
    // TEST DATABASE HELPERS (Real migrations and historical formats)
    // ==========================================

    // Uses a project-local isolated database and applies the actual EF Core migrations.
    private static async Task WithDatabaseAsync(
        Func<LogRepository, CoffeeLoyaltyDbContextFactory, Task> test)
    {
        using var database = new EfTestDatabase();

        await using (var context = database.Factory.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        await test(new LogRepository(database.Factory), database.Factory);
    }

    // Raw SQL is used only to simulate historical textual timestamps.
    // EF Core still parameterizes both values; the repository reads them through LINQ.
    private static async Task InsertHistoricalLogAsync(
        CoffeeLoyaltyDbContextFactory factory, string description, string timestamp)
    {
        await using var context = factory.CreateDbContext();
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO LOGS (objectID, employeeID, objectType, actionType, description, timeStamp)
            VALUES (NULL, NULL, 'System', 'LogTest', {description}, {timestamp});
            """);
    }
}
