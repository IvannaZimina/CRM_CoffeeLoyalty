// Overview of what is checked in this file:
// 1. Valid manager login: sets session ID 2, grants Manager & Cashier rights, logs LogLogin.
// 2. Wrong or null manager password: fails with INVALID_CREDENTIALS, keeps session closed, logs ErrorLogin without password leak.
// 3. Cashier login without password: succeeds, grants Cashier right, denies Manager right.
// 4. Wrong role or inactive employee: login fails and leaves session unauthenticated.
// 5. Failed switch to missing user: clears prior manager session and Manager right.
// 6. Logout: logs previous actor ID 2 in LogLogout and clears session & permissions.
// 7. Legacy seed manager login: accepts initial demo hash, upgrades to PBKDF2, updates repository once.
// 8. Legacy SHA256 hash on non-seed user: rejected.
// 9. Fresh SQLite DB with seed data: PBKDF2 manager hash works, login/logout succeed, logs store manager ID.
// 10. Direct login switch (Manager #2 -> Cashier #3): logs LogLogout for ID 2, switches to ID 3, revokes Manager right.
// 11. Cancellation during login audit: throws OperationCanceledException, leaves session logged out and role denied.
// 12. Legacy SHA256 hash with non-seed password: rejected and user stays logged out.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.AuthServiceTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.Data;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Repositories;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.Core.Validation;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Staff login, logout, roles, permissions, password hash upgrade, and login audit logs.
public class AuthServiceTests(ITestOutputHelper output)
{
    // Used to print test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // Manager logs in with a valid password.
    // Login succeeds, session has manager id, both Manager and Cashier rights are granted, LogLogin is saved.
    [Fact]
    public async Task Manager_ValidPassword_SignsInAndGrantsPermissions()
    {
        // Create manager account with hashed password and test helpers in memory.
        Employee manager = MakeEmployee(2, "manager", UserRole.Manager, PasswordHasher.HashPassword("correct"));
        FakeEmployees employees = new(manager);
        EmployeeSession session = new();
        FakeLogs logs = new();
        AuthService auth = new(employees, logs, session);

        // Try to log in as manager with the right password.
        OperationResult result = await auth.LoginAsync("manager", UserRole.Manager, "correct");

        // Check login success, active session id, role permissions, and LogLogin entry.
        Assert.True(result.IsSuccess);
        Assert.Equal(2, session.EmployeeId);
        Assert.True(auth.HasPermission(UserRole.Manager));
        Assert.True(auth.HasPermission(UserRole.Cashier));
        Assert.Contains(logs.Events, x => x.action == "LogLogin");

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Manager valid password login: signs in, sets session ID 2, grants Manager/Cashier roles, saves LogLogin",
        [
            ("Manager login result", result.IsSuccess.ToString(), "True (signed in)"),
            ("Active session employee ID", session.EmployeeId?.ToString() ?? "null", "2 (manager)"),
            ("Manager permission granted", auth.HasPermission(UserRole.Manager).ToString(), "True (allowed)"),
            ("Cashier permission granted", auth.HasPermission(UserRole.Cashier).ToString(), "True (allowed for manager)"),
            ("LogLogin events recorded", logs.Events.Count(x => x.action == "LogLogin").ToString(), ">= 1 (LogLogin saved)")
        ]));
    }

    // Manager tries to log in with a wrong password or null password.
    // Login fails with INVALID_CREDENTIALS, no session starts, ErrorLogin is saved, wrong password is not in logs.
    [Theory]
    [InlineData("incorrect")]
    [InlineData(null)]
    public async Task Manager_InvalidPassword_DeniedWithoutSession(string? password)
    {
        // Create manager account with real password hash and empty session/logs.
        Employee manager = MakeEmployee(2, "manager", UserRole.Manager, PasswordHasher.HashPassword("correct"));
        EmployeeSession session = new();
        FakeLogs logs = new();
        AuthService auth = new(new FakeEmployees(manager), logs, session);

        // Try to log in with wrong or empty password.
        OperationResult result = await auth.LoginAsync("manager", UserRole.Manager, password);

        // Check login failure, error code, no session, ErrorLogin entry, and no password leak in logs.
        Assert.False(result.IsSuccess);
        Assert.Equal("INVALID_CREDENTIALS", result.ErrorCode);
        Assert.False(session.IsAuthenticated);
        Assert.Contains(logs.Events, x => x.action == "ErrorLogin");
        Assert.All(logs.Events, e => Assert.DoesNotContain("incorrect", e.description));

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build($"Manager invalid password ({password ?? "null"}): fails with INVALID_CREDENTIALS, keeps session closed, logs ErrorLogin",
        [
            ("Login with invalid password succeeded", result.IsSuccess.ToString(), "False (denied)"),
            ("Returned error code", result.ErrorCode ?? "none", "INVALID_CREDENTIALS"),
            ("Session authenticated state", session.IsAuthenticated.ToString(), "False (no session)"),
            ("ErrorLogin events recorded", logs.Events.Count(x => x.action == "ErrorLogin").ToString(), ">= 1 (ErrorLogin saved)"),
            ("Wrong password present in logs", logs.Events.Any(e => e.description.Contains("incorrect")).ToString(), "False (not logged)")
        ]));
    }

    // Cashier logs in with no password.
    // Login succeeds, Cashier right is granted, Manager right is denied.
    [Fact]
    public async Task Cashier_CanSignInWithoutPassword_ButCannotManage()
    {
        // Create active cashier account and auth service.
        Employee cashier = MakeEmployee(3, "cashier", UserRole.Cashier, "test-hash");
        AuthService auth = new(new FakeEmployees(cashier), new FakeLogs(), new EmployeeSession());

        // Log in as cashier without password.
        OperationResult result = await auth.LoginAsync("cashier", UserRole.Cashier);

        // Check login success and role access limits.
        Assert.True(result.IsSuccess);
        Assert.True(auth.HasPermission(UserRole.Cashier));
        Assert.False(auth.HasPermission(UserRole.Manager));

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Cashier passwordless login: succeeds, grants Cashier permission, denies Manager permission",
        [
            ("Cashier passwordless login result", result.IsSuccess.ToString(), "True (signed in)"),
            ("Cashier permission granted", auth.HasPermission(UserRole.Cashier).ToString(), "True (allowed)"),
            ("Manager permission granted", auth.HasPermission(UserRole.Manager).ToString(), "False (denied)")
        ]));
    }

    // Manager logs in as Cashier, and an inactive Cashier tries to log in.
    // Both logins fail and user stays logged out.
    [Fact]
    public async Task IncorrectRoleOrInactiveEmployee_Denied()
    {
        // Create active manager and deactivated cashier.
        Employee manager = MakeEmployee(2, "manager", UserRole.Manager, PasswordHasher.HashPassword("correct"));
        Employee cashier = MakeEmployee(3, "cashier", UserRole.Cashier, "test-hash");
        cashier.IsActive = false;
        AuthService auth = new(new FakeEmployees(manager, cashier), new FakeLogs(), new EmployeeSession());

        // Try login with wrong role and login for inactive account.
        OperationResult wrongRole = await auth.LoginAsync("manager", UserRole.Cashier);
        OperationResult inactive = await auth.LoginAsync("cashier", UserRole.Cashier);

        // Check both attempts are rejected and no one is logged in.
        Assert.False(wrongRole.IsSuccess);
        Assert.False(inactive.IsSuccess);
        Assert.False(auth.IsAuthenticated);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Wrong role or inactive employee login: both fail and leave user unauthenticated",
        [
            ("Manager signing in as Cashier succeeded", wrongRole.IsSuccess.ToString(), "False (wrong role)"),
            ("Inactive cashier login succeeded", inactive.IsSuccess.ToString(), "False (inactive account)"),
            ("Session authenticated after attempts", auth.IsAuthenticated.ToString(), "False (logged out)")
        ]));
    }

    // Manager logs in, then tries to switch to a user that does not exist.
    // Failed switch clears the earlier session and removes Manager rights.
    [Fact]
    public async Task FailedUserSwitch_ClearsPreviousManagerAccess()
    {
        // Create manager and auth service.
        Employee manager = MakeEmployee(2, "manager", UserRole.Manager, PasswordHasher.HashPassword("correct"));
        EmployeeSession session = new();
        AuthService auth = new(new FakeEmployees(manager), new FakeLogs(), session);

        // First log in as manager, then try logging in as unknown user.
        OperationResult first = await auth.LoginAsync("manager", UserRole.Manager, "correct");
        OperationResult second = await auth.LoginAsync("missing", UserRole.Cashier);

        // Check old manager session and rights are wiped after failed login.
        Assert.True(first.IsSuccess);
        Assert.False(second.IsSuccess);
        Assert.False(auth.HasPermission(UserRole.Manager));
        Assert.Null(session.EmployeeId);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Failed user switch to unknown account: clears previous manager session and Manager permission",
        [
            ("Initial manager login result", first.IsSuccess.ToString(), "True (signed in first)"),
            ("Switch to missing user succeeded", second.IsSuccess.ToString(), "False (user not found)"),
            ("Manager permission after failed switch", auth.HasPermission(UserRole.Manager).ToString(), "False (cleared)"),
            ("Session employee ID after failed switch", session.EmployeeId?.ToString() ?? "null", "null (cleared)")
        ]));
    }

    // Manager logs in and then logs out.
    // Logout succeeds, session and rights clear, LogLogout saves id 2.
    [Fact]
    public async Task Logout_LogsOldActorThenClearsSession()
    {
        // Sign in as manager with id 2.
        Employee manager = MakeEmployee(2, "manager", UserRole.Manager, PasswordHasher.HashPassword("correct"));
        EmployeeSession session = new();
        FakeLogs logs = new();
        AuthService auth = new(new FakeEmployees(manager), logs, session);
        await auth.LoginAsync("manager", UserRole.Manager, "correct");

        // Log out current user.
        OperationResult logout = await auth.LogoutAsync();

        // Check session is closed, rights removed, and LogLogout kept manager id 2.
        Assert.True(logout.IsSuccess);
        Assert.False(auth.IsAuthenticated);
        Assert.False(auth.HasPermission(UserRole.Manager));
        Assert.Contains(logs.Events, e => e.action == "LogLogout" && e.objectId == 2);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Logout after manager login: logs LogLogout with actor ID 2, then clears session and permissions",
        [
            ("LogoutAsync result", logout.IsSuccess.ToString(), "True (logged out)"),
            ("Authenticated after logout", auth.IsAuthenticated.ToString(), "False (session cleared)"),
            ("Manager permission after logout", auth.HasPermission(UserRole.Manager).ToString(), "False (cleared)"),
            ("LogLogout actor ID recorded", logs.Events.FirstOrDefault(e => e.action == "LogLogout").objectId?.ToString() ?? "null", "2 (previous manager)")
        ]));
    }

    // Manager with an old SHA256 hash logs in using the initial password.
    // Login succeeds, hash upgrades to PBKDF2, repository updates once.
    [Fact]
    public async Task LegacyManagerLogin_UpgradesOldHashToPbkdf2()
    {
        // Build old SHA256 hash for initial manager password.
        string plainPassword = "ChangeMe!Manager123";
        string legacy = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"manager:{plainPassword}")));
        Employee manager = MakeEmployee(2, "manager", UserRole.Manager, legacy);
        FakeEmployees employees = new(manager);
        AuthService auth = new(employees, new FakeLogs(), new EmployeeSession());

        // Log in with plain password.
        OperationResult result = await auth.LoginAsync("manager", UserRole.Manager, plainPassword);

        // Check login succeeds, password hash is now PBKDF2, and UpdateAsync ran once.
        Assert.True(result.IsSuccess);
        Assert.True(PasswordHasher.VerifyPassword(plainPassword, manager.EmployeePassword));
        Assert.Equal(1, employees.UpdateCount);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Legacy seed manager login: succeeds, upgrades hash to PBKDF2, updates employee repository once",
        [
            ("Legacy seed login result", result.IsSuccess.ToString(), "True (signed in)"),
            ("Password verifies as PBKDF2 after login", PasswordHasher.VerifyPassword(plainPassword, manager.EmployeePassword).ToString(), "True (upgraded)"),
            ("Repository UpdateAsync call count", employees.UpdateCount.ToString(), "1 (single write)")
        ]));
    }

    // User "alex" tries to log in with an old-style hash made for "alex".
    // Old-style hash is rejected for non-seed users.
    [Fact]
    public async Task UnrelatedLegacyHash_IsNotAccepted()
    {
        // Build old SHA256 hash for a custom user "alex".
        const string password = "legacy-only";
        string legacy = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"alex:{password}")));
        Employee employee = MakeEmployee(7, "alex", UserRole.Manager, legacy);
        AuthService auth = new(new FakeEmployees(employee), new FakeLogs(), new EmployeeSession());

        // Try to log in with that old hash.
        OperationResult result = await auth.LoginAsync("alex", UserRole.Manager, password);

        // Check login is rejected.
        Assert.False(result.IsSuccess);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Non-seed user 'alex' with legacy SHA256 hash: login rejected",
        [
            ("Employee tested", employee.EmployeeName, "alex (non-seed)"),
            ("Login with legacy hash succeeded", result.IsSuccess.ToString(), "False (rejected)")
        ]));
    }

    // Creates a fresh SQLite database with seed data, logs in and logs out as seeded manager.
    // Seeded hash is PBKDF2, login and logout work, LogLogin and LogLogout store manager id.
    [Fact]
    public async Task SeededManager_UsesModernHashOnFreshDatabase()
    {
        // Create temp SQLite database file path.
        string file = Path.Combine(Path.GetTempPath(), $"coffee_auth68_{Guid.NewGuid():N}.db");
        try
        {
            // Create tables and seed data, then load seeded manager from database.
            SqliteConnectionFactory factory = new(file);
            new DatabaseInitializer(factory, new SeedDataFactory()).Initialize();
            EmployeeRepository employees = new(factory);
            Employee? manager = await employees.GetByNameAsync("manager");

            // Check seeded manager exists and password is stored as PBKDF2.
            Assert.NotNull(manager);
            Assert.True(PasswordHasher.VerifyPassword("ChangeMe!Manager123", manager.EmployeePassword));

            // Wire real repositories and services to the SQLite database.
            EmployeeSession session = new();
            LogRepository logRepository = new(factory);
            LogService logs = new(logRepository, session);
            AuthService auth = new(employees, logs, session);

            // Log in as seeded manager and check session state.
            OperationResult login = await auth.LoginAsync("manager", UserRole.Manager, "ChangeMe!Manager123");
            Assert.True(login.IsSuccess);
            Assert.True(session.IsAuthenticated);

            // Log out and check session is closed.
            OperationResult logout = await auth.LogoutAsync();
            Assert.True(logout.IsSuccess);
            Assert.False(session.IsAuthenticated);

            // Load LogLogin and LogLogout rows from SQLite and check manager id is saved.
            LogEntry loginLog = Assert.Single(await logRepository.GetByActionTypeAsync("LogLogin"));
            LogEntry logoutLog = Assert.Single(await logRepository.GetByActionTypeAsync("LogLogout"));
            Assert.Equal(manager.Id, loginLog.EmployeeId);
            Assert.Equal(manager.Id, logoutLog.EmployeeId);
            Assert.Equal(manager.Id, loginLog.ObjectId);
            Assert.Equal(manager.Id, logoutLog.ObjectId);

            // Print summary table for this test.
            _output.WriteLine(TestReportTableBuilder.Build("Fresh SQLite database with seed data: PBKDF2 hash valid, login/logout succeed, logs store manager ID",
            [
                ("Seeded manager ID", manager.Id.ToString(), "Seeded manager"),
                ("Login and logout results", $"{login.IsSuccess} / {logout.IsSuccess}", "True / True (ok)"),
                ("LogLogin EmployeeId / ObjectId", $"{loginLog.EmployeeId} / {loginLog.ObjectId}", $"Both {manager.Id}"),
                ("LogLogout EmployeeId / ObjectId", $"{logoutLog.EmployeeId} / {logoutLog.ObjectId}", $"Both {manager.Id}")
            ]));
        }
        finally
        {
            // Release SQLite pool and delete temp database file.
            TestDatabasePool.Clear(file);
            if (File.Exists(file)) File.Delete(file);
        }
    }

    // Manager logs in, then logs in as Cashier without calling Logout first.
    // Session switches to Cashier id 3, Manager right is gone, log order is LogLogin, LogLogout (id 2), LogLogin.
    [Fact]
    public async Task SwitchingToCashier_LogsPreviousLogoutAndRemovesManagerAccess()
    {
        // Create manager (id 2), cashier (id 3), and auth service.
        Employee manager = MakeEmployee(2, "manager", UserRole.Manager, PasswordHasher.HashPassword("correct"));
        Employee cashier = MakeEmployee(3, "cashier", UserRole.Cashier, "test-hash");
        EmployeeSession session = new();
        FakeLogs logs = new();
        AuthService auth = new(new FakeEmployees(manager, cashier), logs, session);

        // Log in as manager, then log in directly as cashier.
        OperationResult first = await auth.LoginAsync("manager", UserRole.Manager, "correct");
        OperationResult second = await auth.LoginAsync("cashier", UserRole.Cashier);

        // Check active user is cashier, manager rights are gone, and log order is right.
        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(3, session.EmployeeId);
        Assert.False(auth.HasPermission(UserRole.Manager));
        Assert.Equal(new[] { "LogLogin", "LogLogout", "LogLogin" }, logs.Events.Select(e => e.action));
        Assert.Equal(2, logs.Events[1].objectId);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Direct switch from Manager (#2) to Cashier (#3): logs LogLogout for #2, switches to #3, revokes Manager role",
        [
            ("Initial manager and direct cashier login", $"{first.IsSuccess} / {second.IsSuccess}", "True / True (switched)"),
            ("Active session employee ID", session.EmployeeId?.ToString() ?? "null", "3 (cashier)"),
            ("Manager permission after switch", auth.HasPermission(UserRole.Manager).ToString(), "False (revoked)"),
            ("Audit log action order", string.Join(" -> ", logs.Events.Select(e => e.action)), "LogLogin -> LogLogout -> LogLogin"),
            ("LogLogout object ID recorded", logs.Events[1].objectId?.ToString() ?? "null", "2 (previous manager)")
        ]));
    }

    // Cancellation token fires right before audit log writes during Cashier login.
    // OperationCanceledException is thrown, session stays logged out, Cashier right is not granted.
    [Fact]
    public async Task LoginCancelledDuringAudit_DoesNotLeaveActiveSession()
    {
        // Cancel token right when LogInfoAsync is called during login.
        using CancellationTokenSource source = new();
        Employee cashier = MakeEmployee(3, "cashier", UserRole.Cashier, "test-hash");
        EmployeeSession session = new();
        FakeLogs logs = new() { BeforeInfo = () => source.Cancel() };
        AuthService auth = new(new FakeEmployees(cashier), logs, session);

        // Run login and capture cancellation error.
        Exception? error = await Record.ExceptionAsync(() =>
            auth.LoginAsync("cashier", UserRole.Cashier, cancellationToken: source.Token));

        // Check cancellation happened and no active session or rights were left behind.
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.False(session.IsAuthenticated);
        Assert.False(auth.HasPermission(UserRole.Cashier));

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Login cancelled during audit write: throws OperationCanceledException, keeps session logged out and role denied",
        [
            ("Exception thrown on cancellation", error?.GetType().Name ?? "none", "OperationCanceledException"),
            ("Session authenticated after cancel", session.IsAuthenticated.ToString(), "False (not started)"),
            ("Cashier permission granted after cancel", auth.HasPermission(UserRole.Cashier).ToString(), "False (not granted)")
        ]));
    }

    // Manager with an old-style hash tries to log in with a password that is not the initial seed password.
    // Login fails and user stays logged out.
    [Fact]
    public async Task NonSeedLegacyHashForManager_IsNotAccepted()
    {
        // Build old SHA256 hash using a non-seed password.
        const string password = "not-original-seed";
        string legacy = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"manager:{password}")));
        Employee manager = MakeEmployee(2, "manager", UserRole.Manager, legacy);
        AuthService auth = new(new FakeEmployees(manager), new FakeLogs(), new EmployeeSession());

        // Try logging in with that password.
        OperationResult result = await auth.LoginAsync("manager", UserRole.Manager, password);

        // Check login fails and user stays unauthenticated.
        Assert.False(result.IsSuccess);
        Assert.False(auth.IsAuthenticated);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Manager legacy SHA256 hash with non-seed password: rejected and user stays logged out",
        [
            ("Login with non-seed password succeeded", result.IsSuccess.ToString(), "False (rejected)"),
            ("Session authenticated state", auth.IsAuthenticated.ToString(), "False (logged out)")
        ]));
    }

    // Helper that creates an Employee object for tests.
    private static Employee MakeEmployee(int id, string name, UserRole role, string hash) =>
        new(name, role, hash) { Id = id };

    // Fake employee list in memory; counts UpdateAsync calls.
    private sealed class FakeEmployees(params Employee[] employees) : IEmployeeRepository
    {
        // Stored test employees.
        private readonly List<Employee> _employees = [.. employees];

        // Number of times UpdateAsync was called.
        public int UpdateCount { get; private set; }

        public Task<IReadOnlyList<Employee>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Employee>>(_employees);

        public Task<Employee?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_employees.FirstOrDefault(x => x.Id == id));

        public Task<Employee?> GetByNameAsync(string employeeName, CancellationToken cancellationToken = default) =>
            Task.FromResult(_employees.FirstOrDefault(x => x.EmployeeName == employeeName));

        public Task<int> AddAsync(Employee employee, CancellationToken cancellationToken = default)
        {
            _employees.Add(employee);
            return Task.FromResult(employee.Id);
        }

        public Task<bool> UpdateAsync(Employee employee, CancellationToken cancellationToken = default)
        {
            UpdateCount++;
            return Task.FromResult(true);
        }
    }

    // Fake log service in memory; BeforeInfo runs before saving info log.
    private sealed class FakeLogs : ILogService
    {
        // Recorded audit events in memory.
        public List<(string action, string description, int? objectId)> Events { get; } = [];

        // Optional hook executed right before logging an info event.
        public Action? BeforeInfo { get; init; }

        public Task<OperationResult> LogInfoAsync(string objectType, string actionType, string description,
            int? objectId = null, CancellationToken cancellationToken = default)
        {
            BeforeInfo?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            Events.Add((actionType, description, objectId));
            return Task.FromResult(OperationResult.Success());
        }

        // Saves an error log event in memory.
        public Task<OperationResult> LogErrorAsync(string objectType, string actionType, string description,
            int? objectId = null, CancellationToken cancellationToken = default)
        {
            Events.Add((actionType, description, objectId));
            return Task.FromResult(OperationResult.Success());
        }

        // Returns an empty log list for tests.
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<LogEntry>>.Success([]));

        // Returns an empty log list for a date range.
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByDateRangeAsync(DateTime startDate, DateTime endDate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<LogEntry>>.Success([]));

        // Returns an empty log list for an action type.
        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByActionTypeAsync(string actionType,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<LogEntry>>.Success([]));
    }
}