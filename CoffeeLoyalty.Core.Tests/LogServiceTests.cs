// Overview of what is checked in this file:
// 1. EmployeeSession state and Clear() reset.
// 2. Rejecting inactive or unsaved session employees.
// 3. Storing actor and object IDs independently.
// 4. Logging system errors without a session.
// 5. Clearing previous manager ID after logout.
// 6. Manager log reading and filtering.
// 7. Denying log reads for non-managers.
// 8. Revoking read access on role switch.
// 9. Redacting secrets and stack traces.
// 10. Rejecting invalid log input early.
// 11. Hiding exception details on repo errors.
// 12. Rejecting invalid date or action filters.
// 13. Propagating cancelled tokens on read/write.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.LogServiceTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

public class LogServiceTests(ITestOutputHelper output) // Defines unit test class for EmployeeSession and LogService with console output helper
{
    private readonly ITestOutputHelper _output = output; // Stores xUnit output helper for printing summary tables

    [Fact] // Marks method as an xUnit fact test
    public void EmployeeSession_UsesOneEmployeeStateAndClearsPermissions() // Verifies session tracks employee context and clears state on Clear()
    {
        EmployeeSession session = new(); // Creates new empty EmployeeSession
        ICurrentEmployeeContext readOnly = session; // Exposes session through read-only context interface

        bool initialAuth = readOnly.IsAuthenticated; // Captures initial authentication state
        int? initialEmployeeId = readOnly.EmployeeId; // Captures initial employee ID
        UserRole? initialRole = readOnly.CurrentRole; // Captures initial role

        Assert.False(initialAuth); // Asserts session starts unauthenticated
        Assert.Null(initialEmployeeId); // Asserts initial EmployeeId is null
        Assert.Null(initialRole); // Asserts initial CurrentRole is null

        session.SetCurrentEmployee(NewEmployee(2, UserRole.Manager)); // Sets active Manager employee with ID 2

        bool activeAuth = readOnly.IsAuthenticated; // Captures authentication state after sign-in
        int? activeEmployeeId = readOnly.EmployeeId; // Captures active employee ID
        UserRole? activeRole = readOnly.CurrentRole; // Captures active employee role

        Assert.True(activeAuth); // Asserts session is authenticated
        Assert.Equal(2, activeEmployeeId); // Asserts EmployeeId is 2
        Assert.Equal(UserRole.Manager, activeRole); // Asserts role is Manager
        Assert.NotNull(session.CurrentEmployee); // Asserts CurrentEmployee is populated

        session.Clear(); // Clears current employee session

        Assert.False(readOnly.IsAuthenticated); // Asserts IsAuthenticated resets to false
        Assert.Null(readOnly.EmployeeId); // Asserts EmployeeId resets to null
        Assert.Null(readOnly.CurrentRole); // Asserts CurrentRole resets to null
        Assert.Null(session.CurrentEmployee); // Asserts CurrentEmployee resets to null

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "EmployeeSession lifecycle: starts empty, stores Manager (ID 2), and clears all state on Clear()", // Explains what this test checks above the table
            [
                ("Initial state before sign-in", $"auth={initialAuth}, id={initialEmployeeId?.ToString() ?? "null"}, role={initialRole?.ToString() ?? "null"}", "Empty / unauthenticated"), // Records initial state
                ("State after setting Manager (ID 2)", $"auth={activeAuth}, id={activeEmployeeId}, role={activeRole}", "Authenticated as Manager #2"), // Records active session state
                ("State after calling Clear()", $"auth={readOnly.IsAuthenticated}, id={readOnly.EmployeeId?.ToString() ?? "null"}, role={readOnly.CurrentRole?.ToString() ?? "null"}", "Cleared back to empty") // Records state after Clear()
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public void EmployeeSession_RejectsInactiveOrUnsavedEmployees() // Verifies SetCurrentEmployee rejects inactive or unsaved (Id <= 0) employees
    {
        EmployeeSession session = new(); // Creates new EmployeeSession
        Employee inactive = NewEmployee(2, UserRole.Manager); // Creates employee with ID 2
        inactive.IsActive = false; // Marks employee as inactive

        ArgumentException inactiveEx = Assert.Throws<ArgumentException>(() => session.SetCurrentEmployee(inactive)); // Asserts inactive employee throws ArgumentException
        ArgumentException unsavedEx = Assert.Throws<ArgumentException>(() => session.SetCurrentEmployee( // Asserts unsaved employee (Id == 0) throws ArgumentException
            new Employee("Unsaved", UserRole.Cashier))); // Creates unsaved Cashier instance
        Assert.False(session.IsAuthenticated); // Asserts session remains unauthenticated after rejected calls

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Session guard on SetCurrentEmployee: inactive and unsaved employees are rejected with ArgumentException", // Explains what this test checks above the table
            [
                ("Inactive employee (IsActive = false)", inactiveEx.GetType().Name, "Rejected (ArgumentException)"), // Records inactive employee rejection
                ("Unsaved employee (Id <= 0)", unsavedEx.GetType().Name, "Rejected (ArgumentException)"), // Records unsaved employee rejection
                ("Session authenticated after rejections", session.IsAuthenticated.ToString(), "False (remains signed out)") // Records session auth status
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task LogInfoAsync_UsesEmployeeIdAndAffectedObjectIdIndependently() // Verifies LogInfoAsync records actor EmployeeId, target ObjectId, and UTC timestamp
    {
        EmployeeSession session = SignedIn(2, UserRole.Cashier); // Creates session signed in as employee ID 2
        FakeLogRepository repository = new(); // Creates in-memory fake log repository
        LogService service = new(repository, session); // Instantiates LogService with repository and session

        OperationResult result = await service.LogInfoAsync( // Writes informational log entry for drink activation
            "DRINKS", "DrinkActivated", "Drink activated.", objectId: 15); // Sets objectType, actionType, description, and objectId 15

        Assert.True(result.IsSuccess); // Asserts log write succeeded
        LogEntry saved = Assert.Single(repository.Items); // Retrieves single saved LogEntry
        Assert.Equal(2, saved.EmployeeId); // Asserts EmployeeId matches signed-in actor ID 2
        Assert.Equal(15, saved.ObjectId); // Asserts ObjectId matches affected drink ID 15
        Assert.Equal("DrinkActivated", saved.ActionType); // Asserts ActionType matches input
        Assert.Equal("Drink activated.", saved.Description); // Asserts Description matches input
        Assert.Equal(DateTimeKind.Utc, saved.TimeStamp.Kind); // Asserts TimeStamp is stored in UTC

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "LogInfoAsync field mapping: saves actor EmployeeId (2) and drink ObjectId (15) independently in UTC", // Explains what this test checks above the table
            [
                ("Whether LogInfoAsync succeeded", result.IsSuccess.ToString(), "True (log saved)"), // Records write result
                ("Saved EmployeeId (signed-in actor)", saved.EmployeeId?.ToString() ?? "null", "2 (actor ID)"), // Records saved EmployeeId
                ("Saved ObjectId (affected drink)", saved.ObjectId?.ToString() ?? "null", "15 (drink ID)"), // Records saved ObjectId
                ("Saved ActionType and Description", $"{saved.ActionType} / {saved.Description}", "DrinkActivated / Drink activated."), // Records saved action and description
                ("Timestamp DateTimeKind", saved.TimeStamp.Kind.ToString(), "Utc") // Records UTC timestamp kind
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task LogErrorAsync_NoSession_StoresSystemEventWithoutActor() // Verifies LogErrorAsync without active session leaves EmployeeId and ObjectId null
    {
        EmployeeSession session = new(); // Creates empty session with no signed-in employee
        FakeLogRepository repository = new(); // Creates in-memory fake log repository
        LogService service = new(repository, session); // Instantiates LogService with unauthenticated session

        OperationResult result = await service.LogErrorAsync( // Logs system startup error without a session
            "System", "ErrorStartup", "Startup failed."); // Sets system error fields

        Assert.True(result.IsSuccess); // Asserts error log write succeeded
        LogEntry saved = Assert.Single(repository.Items); // Retrieves single saved LogEntry
        Assert.Null(saved.EmployeeId); // Asserts EmployeeId is null when no employee is signed in
        Assert.Null(saved.ObjectId); // Asserts ObjectId is null when omitted

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "LogErrorAsync without session: system event saved with null EmployeeId and null ObjectId", // Explains what this test checks above the table
            [
                ("Whether LogErrorAsync succeeded", result.IsSuccess.ToString(), "True (system log saved)"), // Records write result
                ("Saved EmployeeId without session", saved.EmployeeId?.ToString() ?? "null", "null (no active user)"), // Records null EmployeeId
                ("Saved ObjectId when omitted", saved.ObjectId?.ToString() ?? "null", "null (system event)") // Records null ObjectId
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task LogInfoAsync_AfterLogout_DoesNotReusePreviousManagerId() // Verifies clearing session stops subsequent logs from reusing prior manager ID
    {
        EmployeeSession session = SignedIn(2, UserRole.Manager); // Signs in as Manager with ID 2
        FakeLogRepository repository = new(); // Creates in-memory fake log repository
        LogService service = new(repository, session); // Instantiates LogService

        await service.LogInfoAsync("System", "LogLogin", "Signed in."); // Writes first log while signed in as Manager ID 2
        session.Clear(); // Clears session (simulating logout)
        await service.LogInfoAsync("System", "LogStartup", "System event."); // Writes second log after session clear

        Assert.Equal(2, repository.Items.Count); // Asserts two log entries were recorded
        Assert.Equal(2, repository.Items[0].EmployeeId); // Asserts first log has Manager ID 2
        Assert.Null(repository.Items[1].EmployeeId); // Asserts second log after logout has null EmployeeId

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Logout clears actor attribution: log before logout has EmployeeId=2, log after logout has null", // Explains what this test checks above the table
            [
                ("Log #1 EmployeeId (before Clear)", repository.Items[0].EmployeeId?.ToString() ?? "null", "2 (Manager while signed in)"), // Records first log EmployeeId
                ("Log #2 EmployeeId (after Clear)", repository.Items[1].EmployeeId?.ToString() ?? "null", "null (previous ID not reused)"), // Records second log EmployeeId
                ("Total logs stored", repository.Items.Count.ToString(), "2 entries") // Records total log count
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task Manager_CanReadAllLogsAndUseBothFilters() // Verifies Manager can read all logs and filter by date range or trimmed actionType
    {
        EmployeeSession session = SignedIn(2, UserRole.Manager); // Signs in as Manager with ID 2
        FakeLogRepository repository = new(); // Creates in-memory fake log repository
        LogService service = new(repository, session); // Instantiates LogService

        DateTime time = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc); // Base UTC timestamp for test entries
        repository.Items.Add(new LogEntry("DRINKS", "DrinkActivated", "Drink enabled", // Adds log entry inside target time window
            objectId: 15, timeStamp: time, employeeId: 2)); // Sets timestamp to base time
        repository.Items.Add(new LogEntry("System", "ErrorStartup", "System failed", // Adds log entry 2 days earlier
            timeStamp: time.AddDays(-2))); // Sets timestamp outside date range

        OperationResult<IReadOnlyList<LogEntry>> all = await service.GetAllAsync(); // Reads all logs as Manager
        OperationResult<IReadOnlyList<LogEntry>> byDate = await service.GetByDateRangeAsync( // Reads logs within +/- 1 hour of base time
            time.AddHours(-1), time.AddHours(1)); // Passes start and end bounds
        OperationResult<IReadOnlyList<LogEntry>> byAction = // Reads logs with padded actionType filter
            await service.GetByActionTypeAsync(" DrinkActivated "); // Passes whitespace-padded actionType

        Assert.True(all.IsSuccess); // Asserts GetAllAsync succeeded
        Assert.Equal(2, all.Value!.Count); // Asserts all 2 logs were returned
        Assert.Single(byDate.Value!); // Asserts 1 log matched the date range
        Assert.Single(byAction.Value!); // Asserts 1 log matched the trimmed actionType
        Assert.Equal(3, repository.ReadCount); // Asserts 3 repository read calls occurred
        Assert.Equal("DrinkActivated", repository.LastActionType); // Asserts actionType was trimmed before querying repository

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Manager log queries: GetAllAsync returns all logs, date range and trimmed actionType filters work", // Explains what this test checks above the table
            [
                ("GetAllAsync returned count", all.Value!.Count.ToString(), "2 (all logs returned)"), // Records GetAllAsync count
                ("GetByDateRangeAsync (+/- 1h) count", byDate.Value!.Count.ToString(), "1 (recent drink log only)"), // Records date filter count
                ("GetByActionTypeAsync(' DrinkActivated ')", byAction.Value!.Count.ToString(), $"1 (trimmed to '{repository.LastActionType}')"), // Records action filter count and trimmed value
                ("Repository read calls executed", repository.ReadCount.ToString(), "3 queries") // Records read call count
            ]));
    }

    [Theory] // Marks method as a parameterized xUnit theory test
    [InlineData(UserRole.Cashier)] // Tests Cashier role denial
    [InlineData(null)] // Tests unauthenticated session denial
    public async Task ManagerOnlyQueries_DenyOtherRolesOrNoSession(UserRole? role) // Verifies non-Manager roles and missing sessions are denied with ACCESS_DENIED
    {
        EmployeeSession session = role.HasValue // Builds signed-in session for role or empty session when null
            ? SignedIn(3, role.Value) // Signs in employee ID 3 with specified role
            : new EmployeeSession(); // Creates unauthenticated session
        FakeLogRepository repository = new(); // Creates fake log repository
        LogService service = new(repository, session); // Instantiates LogService

        OperationResult<IReadOnlyList<LogEntry>> all = await service.GetAllAsync(); // Attempts GetAllAsync
        OperationResult<IReadOnlyList<LogEntry>> byDate = await service.GetByDateRangeAsync( // Attempts GetByDateRangeAsync
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow); // Passes valid date range
        OperationResult<IReadOnlyList<LogEntry>> byAction = // Attempts GetByActionTypeAsync
            await service.GetByActionTypeAsync("LogPurchase"); // Passes actionType filter

        Assert.Equal("ACCESS_DENIED", all.ErrorCode); // Asserts GetAllAsync returned ACCESS_DENIED
        Assert.Equal("ACCESS_DENIED", byDate.ErrorCode); // Asserts GetByDateRangeAsync returned ACCESS_DENIED
        Assert.Equal("ACCESS_DENIED", byAction.ErrorCode); // Asserts GetByActionTypeAsync returned ACCESS_DENIED
        Assert.Equal(0, repository.ReadCount); // Asserts repository was never queried

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Restricted log queries: non-Manager role or no session is denied with ACCESS_DENIED and 0 DB reads", // Explains what this test checks above the table
            [
                ("Caller role tested", role?.ToString() ?? "<none / logged out>", "Manager required"), // Records tested caller role
                ("GetAllAsync error code", all.ErrorCode ?? "none", "ACCESS_DENIED"), // Records GetAllAsync error code
                ("GetByDateRangeAsync error code", byDate.ErrorCode ?? "none", "ACCESS_DENIED"), // Records GetByDateRangeAsync error code
                ("GetByActionTypeAsync error code", byAction.ErrorCode ?? "none", "ACCESS_DENIED"), // Records GetByActionTypeAsync error code
                ("Repository read calls made", repository.ReadCount.ToString(), "0 (blocked before read)") // Records repository read count
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task SwitchingFromManagerToCashier_RevokesLogReadPermission() // Verifies switching active user from Manager to Cashier revokes log read access
    {
        EmployeeSession session = SignedIn(2, UserRole.Manager); // Signs in as Manager ID 2
        FakeLogRepository repository = new(); // Creates fake log repository
        LogService service = new(repository, session); // Instantiates LogService

        bool allowedAsManager = (await service.GetAllAsync()).IsSuccess; // Checks GetAllAsync succeeds as Manager
        Assert.True(allowedAsManager); // Asserts Manager can read logs

        session.SetCurrentEmployee(NewEmployee(3, UserRole.Cashier)); // Switches session to Cashier ID 3
        OperationResult<IReadOnlyList<LogEntry>> afterSwitch = await service.GetAllAsync(); // Attempts GetAllAsync as Cashier
        Assert.Equal("ACCESS_DENIED", afterSwitch.ErrorCode); // Asserts access is now denied with ACCESS_DENIED
        Assert.Equal(1, repository.ReadCount); // Asserts only the initial Manager read reached repository

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Role switch from Manager to Cashier: log reading works initially then returns ACCESS_DENIED", // Explains what this test checks above the table
            [
                ("GetAllAsync while Manager", allowedAsManager.ToString(), "True (allowed)"), // Records Manager read result
                ("GetAllAsync after switching to Cashier", afterSwitch.ErrorCode ?? "none", "ACCESS_DENIED (revoked)"), // Records Cashier read result
                ("Total repository reads executed", repository.ReadCount.ToString(), "1 (second call blocked)") // Records repository read count
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task UnsafeDescriptions_AreReplacedWithSafeText() // Verifies secrets and stack traces in log descriptions are redacted to safe text
    {
        FakeLogRepository repository = new(); // Creates fake log repository
        LogService service = new(repository, new EmployeeSession()); // Instantiates LogService

        Assert.True((await service.LogInfoAsync("System", "LogTest", // Logs info entry containing secret value
            "password=private-secret-value")).IsSuccess); // Passes secret string in description
        Assert.True((await service.LogErrorAsync("System", "ErrorTest", // Logs error entry containing stack trace and file path
            "InvalidOperationException: internal exception\n   at C:\\private\\code.cs")).IsSuccess); // Passes stack trace in description

        Assert.Equal(2, repository.Items.Count); // Asserts both entries were stored
        Assert.All(repository.Items, item => // Asserts both entries had their descriptions redacted
        {
            Assert.Equal(CoreResources.LogServiceDetailsRedacted, item.Description); // Asserts redacted placeholder text is stored
            Assert.DoesNotContain("private-secret-value", item.Description); // Asserts secret is not present
            Assert.DoesNotContain("code.cs", item.Description); // Asserts file path is not present
        });

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Sensitive log redaction: secrets and stack traces are replaced with safe redacted text", // Explains what this test checks above the table
            [
                ("Secret input sanitized", "password=private-secret-value", $"Replaced with '{CoreResources.LogServiceDetailsRedacted}'"), // Records secret redaction
                ("Stack trace input sanitized", "InvalidOperationException ... code.cs", $"Replaced with '{CoreResources.LogServiceDetailsRedacted}'"), // Records stack trace redaction
                ("Sensitive strings leaked in stored logs", repository.Items.Any(i => i.Description.Contains("private-secret-value") || i.Description.Contains("code.cs")).ToString(), "False (no sensitive data leaked)") // Records leak check
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task InvalidLogInput_IsRejectedBeforeStorage() // Verifies blank objectType or non-positive objectId returns INVALID_LOG without storing
    {
        FakeLogRepository repository = new(); // Creates fake log repository
        LogService service = new(repository, new EmployeeSession()); // Instantiates LogService

        OperationResult blank = await service.LogInfoAsync(" ", "LogTest", "Description"); // Attempts log with whitespace objectType
        OperationResult badId = await service.LogErrorAsync("System", "ErrorTest", "Description", 0); // Attempts log with invalid objectId 0

        Assert.Equal("INVALID_LOG", blank.ErrorCode); // Asserts blank objectType returns INVALID_LOG
        Assert.Equal("INVALID_LOG", badId.ErrorCode); // Asserts objectId 0 returns INVALID_LOG
        Assert.Empty(repository.Items); // Asserts nothing was saved to repository

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Invalid log arguments: blank objectType or objectId <= 0 fails with INVALID_LOG before storage", // Explains what this test checks above the table
            [
                ("Blank objectType (' ') error code", blank.ErrorCode ?? "none", "INVALID_LOG"), // Records blank objectType error code
                ("Non-positive objectId (0) error code", badId.ErrorCode ?? "none", "INVALID_LOG"), // Records invalid objectId error code
                ("Entries saved in repository", repository.Items.Count.ToString(), "0 (rejected before write)") // Records stored item count
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task RepositoryFailures_DoNotExposeExceptionDetails() // Verifies repository write/read errors return structured codes without leaking internal messages
    {
        EmployeeSession session = SignedIn(2, UserRole.Manager); // Signs in as Manager ID 2
        FakeLogRepository repository = new() { ThrowOnWrite = true, ThrowOnRead = true }; // Configures repository to throw on write and read
        LogService service = new(repository, session); // Instantiates LogService

        OperationResult write = await service.LogErrorAsync( // Attempts to write log when repository throws
            "System", "ErrorTest", "Safe event description."); // Passes safe description
        OperationResult<IReadOnlyList<LogEntry>> read = await service.GetAllAsync(); // Attempts to read logs when repository throws

        Assert.Equal("LOG_WRITE_FAILED", write.ErrorCode); // Asserts write failure code is LOG_WRITE_FAILED
        Assert.Equal("LOG_READ_FAILED", read.ErrorCode); // Asserts read failure code is LOG_READ_FAILED
        Assert.DoesNotContain("private-password-value", write.ErrorMessage!); // Asserts internal exception text is not exposed in write error
        Assert.DoesNotContain("private-password-value", read.ErrorMessage!); // Asserts internal exception text is not exposed in read error

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Repository exceptions: mapped to LOG_WRITE_FAILED / LOG_READ_FAILED without leaking exception message", // Explains what this test checks above the table
            [
                ("Error code when repository write throws", write.ErrorCode ?? "none", "LOG_WRITE_FAILED"), // Records write error code
                ("Error code when repository read throws", read.ErrorCode ?? "none", "LOG_READ_FAILED"), // Records read error code
                ("Internal exception text leaked in errors", (write.ErrorMessage!.Contains("private-password-value") || read.ErrorMessage!.Contains("private-password-value")).ToString(), "False (details hidden)") // Records leak check
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task InvalidFilters_AreReturnedAsStructuredFailures() // Verifies inverted date range or blank actionType returns INVALID_FILTER
    {
        LogService service = new(new FakeLogRepository(), SignedIn(2, UserRole.Manager)); // Creates LogService signed in as Manager
        DateTime time = DateTime.UtcNow; // Reference UTC timestamp

        OperationResult<IReadOnlyList<LogEntry>> range = // Queries inverted date range where start > end
            await service.GetByDateRangeAsync(time.AddDays(1), time); // Passes startDate 1 day ahead of endDate
        OperationResult<IReadOnlyList<LogEntry>> action = // Queries blank actionType filter
            await service.GetByActionTypeAsync(" "); // Passes whitespace actionType

        Assert.Equal("INVALID_FILTER", range.ErrorCode); // Asserts invalid date range returns INVALID_FILTER
        Assert.Equal("INVALID_FILTER", action.ErrorCode); // Asserts blank actionType returns INVALID_FILTER

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Invalid query filters: inverted date range and blank actionType return INVALID_FILTER", // Explains what this test checks above the table
            [
                ("Date range with startDate > endDate", range.ErrorCode ?? "none", "INVALID_FILTER"), // Records date range error code
                ("Blank actionType (' ') filter", action.ErrorCode ?? "none", "INVALID_FILTER") // Records blank actionType error code
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task CancelledRequests_PropagateCancellation() // Verifies pre-cancelled token throws OperationCanceledException on read and write
    {
        using CancellationTokenSource source = new(); // Creates CancellationTokenSource
        source.Cancel(); // Cancels token immediately
        LogService service = new(new FakeLogRepository(), SignedIn(2, UserRole.Manager)); // Creates LogService signed in as Manager

        Exception readEx = await Assert.ThrowsAnyAsync<OperationCanceledException>( // Asserts GetAllAsync propagates cancellation
            () => service.GetAllAsync(source.Token)); // Passes cancelled token to GetAllAsync
        Exception writeEx = await Assert.ThrowsAnyAsync<OperationCanceledException>( // Asserts LogInfoAsync propagates cancellation
            () => service.LogInfoAsync("System", "LogTest", "Test", cancellationToken: source.Token)); // Passes cancelled token to LogInfoAsync

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Cancelled CancellationToken: GetAllAsync and LogInfoAsync propagate OperationCanceledException", // Explains what this test checks above the table
            [
                ("GetAllAsync with cancelled token", readEx.GetType().Name, "OperationCanceledException"), // Records read cancellation exception
                ("LogInfoAsync with cancelled token", writeEx.GetType().Name, "OperationCanceledException") // Records write cancellation exception
            ]));
    }

    private static Employee NewEmployee(int id, UserRole role) => // Helper creating an Employee instance with given ID and role
        new($"Employee {id}", role) { Id = id }; // Instantiates Employee with generated name and specified ID

    private static EmployeeSession SignedIn(int id, UserRole role) // Helper creating an EmployeeSession already signed in as specified employee
    {
        EmployeeSession session = new(); // Creates new session
        session.SetCurrentEmployee(NewEmployee(id, role)); // Sets employee as current session user
        return session; // Returns authenticated session
    }

    private sealed class FakeLogRepository : ILogRepository // Fake ILogRepository storing log entries in memory for unit tests
    {
        public List<LogEntry> Items { get; } = []; // In-memory list of recorded LogEntry items
        public int ReadCount { get; private set; } // Tracks how many read queries were executed
        public bool ThrowOnWrite { get; set; } // Simulates write failure when true
        public bool ThrowOnRead { get; set; } // Simulates read failure when true
        public string? LastActionType { get; private set; } // Stores last actionType filter passed to GetByActionTypeAsync

        public Task<int> AddAsync(LogEntry logEntry, CancellationToken cancellationToken = default) // Adds log entry or throws simulated write error
        {
            if (ThrowOnWrite) // Checks if write exception simulation is enabled
            {
                throw new InvalidOperationException("private-password-value"); // Throws exception containing sensitive text
            }

            logEntry.Id = Items.Count + 1; // Assigns sequential synthetic ID
            Items.Add(logEntry); // Appends log entry to in-memory list
            return Task.FromResult(logEntry.Id); // Returns assigned ID
        }

        public Task<IReadOnlyList<LogEntry>> GetAllAsync(CancellationToken cancellationToken = default) // Returns all stored logs after read hook
        {
            BeforeRead(); // Increments ReadCount and checks ThrowOnRead
            return Task.FromResult<IReadOnlyList<LogEntry>>(Items.AsReadOnly()); // Returns read-only list of logs
        }

        public Task<IReadOnlyList<LogEntry>> GetByDateRangeAsync( // Filters stored logs by inclusive start and end timestamps
            DateTime startDate, DateTime endDate, CancellationToken cancellationToken = default) // Range bounds and cancellation token
        {
            BeforeRead(); // Increments ReadCount and checks ThrowOnRead
            return Task.FromResult<IReadOnlyList<LogEntry>>( // Returns matching logs as read-only list
                Items.Where(item => item.TimeStamp >= startDate && item.TimeStamp <= endDate).ToList()); // Filters entries within range
        }

        public Task<IReadOnlyList<LogEntry>> GetByActionTypeAsync( // Filters stored logs by exact actionType match
            string actionType, CancellationToken cancellationToken = default) // Target actionType and cancellation token
        {
            BeforeRead(); // Increments ReadCount and checks ThrowOnRead
            LastActionType = actionType; // Records filter value received from caller
            return Task.FromResult<IReadOnlyList<LogEntry>>( // Returns matching logs as read-only list
                Items.Where(item => item.ActionType == actionType).ToList()); // Filters entries by actionType
        }

        private void BeforeRead() // Increments read counter and optionally throws simulated read error
        {
            ReadCount++; // Increments repository read call counter
            if (ThrowOnRead) // Checks if read exception simulation is enabled
            {
                throw new InvalidOperationException("private-password-value"); // Throws exception containing sensitive text
            }
        }
    }
}