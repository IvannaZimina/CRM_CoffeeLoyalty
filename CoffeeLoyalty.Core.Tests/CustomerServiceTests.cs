using CoffeeLoyalty.Infrastructure.Data;
// Overview of what is checked in this file:
// 1. Customer registration by Cashier and Manager with name trimming, card issue, and audit logs.
// 2. Rollback of customer creation and ID reset when card insert fails.
// 3. Fallback to General category when Basic category is renamed or missing.
// 4. Rejection of customer registration when no initial category exists.
// 5. Blocking Cashier from picking a higher tier or starting bonus during registration.
// 6. Allowing Manager to register a customer directly into an existing higher tier.
// 7. Rejecting registration with blank name, future birth date, or unknown category.
// 8. Reading all/active customers, case-insensitive search, and lookup by ID or card.
// 9. Returning structured errors for invalid/missing IDs and empty list for no-match search.
// 10. Blocking Cashier from all manager operations and logging access-denied events.
// 11. Blocking logged-out users from reading or registering customers.
// 12. Updating customer profile while preserving balance, category, status, and timestamp.
// 13. Changing customer category while preserving other fields and rejecting unknown categories.
// 14. Blocking and unblocking customer and card independently with audit logging.
// 15. Issuing unique cards only to active existing customers.
// 16. Propagating cancellation token and avoiding database writes when cancelled.
// 17. Keeping registration committed even if audit logging fails afterward.
// 18. Rolling back both inserts when cancellation occurs just before commit.
// 19. Searching for active and inactive customers using Core resource values.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.CustomerServiceTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.Core.resources;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Integration tests for CustomerService on a real SQLite database created by EF Core migrations: registration, reads, role permissions, blocks, and audit.
public class CustomerServiceTests(ITestOutputHelper output)
{
    // Prints test tables into console output.
    private readonly ITestOutputHelper _output = output;

    // ==========================================
    // REGISTRATION (Customer creation, validation and atomic card issuance)
    // ==========================================

    // Cashier and manager register customer " Anna " with extra spaces.
    // Customer (trimmed name, Basic category, 0 bonuses, active) and active card are created;
    // LogCustomerRegistered and LogCardIssued are recorded with employee and object IDs.
    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task Registration_CreatesCustomerAndCardAndAuditEntries(UserRole role)
    {
        await using TestDatabase db = new(role);

        // Register customer with leading/trailing spaces.
        OperationResult<LoyaltyCard> result = await db.Service.RegisterCustomerAsync(" Anna ");
        Assert.True(result.IsSuccess, result.ErrorMessage);
        LoyaltyCard card = Assert.IsType<LoyaltyCard>(result.Value);

        // Read saved customer, cards, and audit logs.
        Customer saved = Assert.Single(await db.Customers.GetAllAsync());
        IReadOnlyList<LoyaltyCard> allCards = await db.Cards.GetAllAsync();
        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();

        // Check customer fields, issued card, and audit entries.
        Assert.Equal("Anna", saved.CustomerName);
        Assert.Equal(db.BasicId, saved.CategoryId);
        Assert.Equal(0, saved.BonusBalance);
        Assert.True(saved.IsActive);
        Assert.True(card.IsActive);
        Assert.Equal(saved.Id, card.CustomerId);
        Assert.Equal(card.Id, Assert.Single(allCards).Id);
        Assert.Contains(logs, l => l.ActionType == "LogCustomerRegistered" && l.EmployeeId == db.EmployeeId && l.ObjectId == saved.Id);
        Assert.Contains(logs, l => l.ActionType == "LogCardIssued" && l.EmployeeId == db.EmployeeId && l.ObjectId == card.Id);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build($"Customer Registration ({role}) Check",
        [
            ("Registration result", result.IsSuccess.ToString(), "CREATED OK"),
            ("Name / Category", $"'{saved.CustomerName}' / {saved.CategoryId}", "MATCHED OK"),
            ("Card ID / Owner", $"{card.Id} / {card.CustomerId}", "ISSUED OK"),
            ("Audit logs count", logs.Count.ToString(), "LOGGED OK")
        ]));
    }

    // Adds a trigger breaking card insert and registers a customer.
    // Registration fails, transaction rolls back (no customer/card, customer ID reset to 0),
    // and ErrorCustomerOperation is logged.
    [Fact]
    public async Task Registration_CardInsertFails_RollsBackCustomerAndInputId()
    {
        await using TestDatabase db = new(UserRole.Cashier);

        // Add trigger that aborts card insert and attempt customer registration.
        db.Sql("CREATE TRIGGER fail_card BEFORE INSERT ON CARDS BEGIN SELECT RAISE(ABORT, 'test failure'); END;");
        Customer customer = new(db.BasicId, "Rollback");
        OperationResult<LoyaltyCard> result = await db.Service.RegisterCustomerAsync(customer);

        // Read database state and logs after failed registration.
        IReadOnlyList<Customer> customers = await db.Customers.GetAllAsync();
        IReadOnlyList<LoyaltyCard> cards = await db.Cards.GetAllAsync();
        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();

        // Check failure, reset ID, empty tables, and error audit log.
        Assert.False(result.IsSuccess);
        Assert.Equal("CUSTOMER_OPERATION_FAILED", result.ErrorCode);
        Assert.Equal(CoreResources.ErrorCustomerOperationFailed, result.ErrorMessage);
        Assert.Equal(0, customer.Id);
        Assert.Empty(customers);
        Assert.Empty(cards);
        Assert.Contains(logs, l => l.ActionType == "ErrorCustomerOperation" && l.EmployeeId == db.EmployeeId);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Registration Rollback On Card Failure Check",
        [
            ("Registration result", result.IsSuccess.ToString(), "FAILED OK"),
            ("Customer ID reset", customer.Id.ToString(), "ZEROED OK"),
            ("Customers / Cards", $"{customers.Count} / {cards.Count}", "ROLLED BACK OK"),
            ("Error log recorded", logs.Any(l => l.ActionType == "ErrorCustomerOperation").ToString(), "LOGGED OK")
        ]));
    }

    // Renames Basic category to General and registers a customer.
    // General is used when Basic is absent; customer gets its ID (not hardcoded).
    [Fact]
    public async Task Registration_UsesGeneralWhenBasicIsAbsent()
    {
        await using TestDatabase db = new(UserRole.Cashier);

        // Rename Basic to General and register a customer.
        await db.RenameInitialCategoryAsync();
        OperationResult<LoyaltyCard> result = await db.Service.RegisterCustomerAsync("General customer");

        // Check registration succeeds and uses the General category ID.
        Assert.True(result.IsSuccess);
        Customer saved = Assert.Single(await db.Customers.GetAllAsync());
        Assert.Equal(db.BasicId, saved.CategoryId);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Registration Uses General Category Check",
        [
            ("Registration result", result.IsSuccess.ToString(), "CREATED OK"),
            ("Assigned category ID", saved.CategoryId.ToString(), "MATCHED OK")
        ]));
    }

    // Deletes initial Basic category and registers a customer.
    // Registration fails with CATEGORY_NOT_FOUND and no customer is created.
    [Fact]
    public async Task Registration_MissingInitialCategory_ReturnsFailure()
    {
        await using TestDatabase db = new(UserRole.Cashier);

        // Remove Basic category and try registering a customer.
        await db.RemoveInitialCategoryAsync();
        OperationResult<LoyaltyCard> result = await db.Service.RegisterCustomerAsync("No category");
        IReadOnlyList<Customer> customers = await db.Customers.GetAllAsync();

        // Check error code and empty customers list.
        Assert.Equal("CATEGORY_NOT_FOUND", result.ErrorCode);
        Assert.Empty(customers);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Registration Without Initial Category Check",
        [
            ("Error code", result.ErrorCode ?? "none", "MATCHED OK"),
            ("Customers in DB", customers.Count.ToString(), "EMPTY OK")
        ]));
    }

    // Cashier tries to register a customer in Silver category and with starting bonus 99.
    // Silver is rejected with ACCESS_DENIED and starting bonus with INVALID_INPUT; no customers created.
    [Fact]
    public async Task Registration_CashierCannotSelectHigherTierOrStartingBonus()
    {
        await using TestDatabase db = new(UserRole.Cashier);

        // Try registering with Silver category and with non-zero starting bonus.
        OperationResult<LoyaltyCard> tier = await db.Service.RegisterCustomerAsync(new Customer(db.SilverId, "Silver"));
        OperationResult<LoyaltyCard> bonus = await db.Service.RegisterCustomerAsync(new Customer(db.BasicId, "Bonus", 99));
        IReadOnlyList<Customer> customers = await db.Customers.GetAllAsync();

        // Check rejection error codes and no customers created.
        Assert.Equal("ACCESS_DENIED", tier.ErrorCode);
        Assert.Equal("INVALID_INPUT", bonus.ErrorCode);
        Assert.Empty(customers);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Cashier Cannot Pick Tier Or Bonus Check",
        [
            ("Higher tier error", tier.ErrorCode ?? "none", "ACCESS_DENIED OK"),
            ("Starting bonus error", bonus.ErrorCode ?? "none", "INVALID_INPUT OK"),
            ("Customers in DB", customers.Count.ToString(), "EMPTY OK")
        ]));
    }

    // Manager registers a customer in existing Silver category.
    // Registration succeeds, customer gets an ID, and gets Silver category.
    [Fact]
    public async Task Registration_ManagerCanSelectExistingCategory()
    {
        await using TestDatabase db = new(UserRole.Manager);

        // Register customer directly into Silver category as manager.
        Customer customer = new(db.SilverId, "Silver customer");
        OperationResult<LoyaltyCard> result = await db.Service.RegisterCustomerAsync(customer);
        Customer saved = Assert.Single(await db.Customers.GetAllAsync());

        // Check success, generated ID, and Silver category.
        Assert.True(result.IsSuccess);
        Assert.True(customer.Id > 0);
        Assert.Equal(db.SilverId, saved.CategoryId);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Manager Picks Existing Category Check",
        [
            ("Registration result", result.IsSuccess.ToString(), "CREATED OK"),
            ("Customer ID", customer.Id.ToString(), "ASSIGNED OK"),
            ("Category ID", saved.CategoryId.ToString(), "SILVER OK")
        ]));
    }

    // Manager registers a customer with blank name, future birth date, and missing category.
    // First two fail with INVALID_INPUT and third with CATEGORY_NOT_FOUND; no customers created.
    [Fact]
    public async Task Registration_InvalidInputsAreRejected()
    {
        await using TestDatabase db = new(UserRole.Manager);

        // Test blank name, future birth date, and non-existent category ID.
        OperationResult<LoyaltyCard> blank = await db.Service.RegisterCustomerAsync("   ");
        OperationResult<LoyaltyCard> future = await db.Service.RegisterCustomerAsync(
            "Future", DateOnly.FromDateTime(DateTime.Today.AddDays(1)));
        OperationResult<LoyaltyCard> missingCategory = await db.Service.RegisterCustomerAsync(new Customer(99999, "Missing"));
        IReadOnlyList<Customer> customers = await db.Customers.GetAllAsync();

        // Check error codes and empty customers table.
        Assert.Equal("INVALID_INPUT", blank.ErrorCode);
        Assert.Equal("INVALID_INPUT", future.ErrorCode);
        Assert.Equal("CATEGORY_NOT_FOUND", missingCategory.ErrorCode);
        Assert.Empty(customers);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Registration Invalid Inputs Check",
        [
            ("Blank name error", blank.ErrorCode ?? "none", "INVALID_INPUT OK"),
            ("Future birth date error", future.ErrorCode ?? "none", "INVALID_INPUT OK"),
            ("Missing category error", missingCategory.ErrorCode ?? "none", "CATEGORY_NOT_FOUND OK"),
            ("Customers in DB", customers.Count.ToString(), "EMPTY OK")
        ]));
    }

    // ==========================================
    // READ OPERATIONS (Customer lookup and resource-based search)
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task CategoryNames_UseStoredIdsAndReflectRenamesWithoutReassignment(UserRole role)
    {
        await using TestDatabase db = new(role);
        var customer = await db.AddCustomerAsync("Test customer", balance: 37);
        var before = await db.Service.GetCategoryNamesAsync();

        await db.RenameInitialCategoryAsync();
        var after = await db.Service.GetCategoryNamesAsync();

        Assert.True(before.IsSuccess);
        Assert.Equal("Basic", before.Value![db.BasicId]);
        Assert.True(after.IsSuccess);
        Assert.Equal("General", after.Value![db.BasicId]);
        Assert.Equal("Silver", after.Value[db.SilverId]);
        Assert.Equal(2, after.Value.Count);

        var matches = await db.Service.SearchCustomersAsync("gENerAl");
        var match = Assert.Single(matches.Value!);
        Assert.Equal(customer.Id, match.Id);
        Assert.Equal(db.BasicId, match.CategoryId);
        Assert.Equal(37, match.BonusBalance);
    }

    [Fact]
    public async Task CategoryNames_RequireAnAuthenticatedEmployee()
    {
        await using TestDatabase db = new(null);
        var result = await db.Service.GetCategoryNamesAsync();

        Assert.Equal("ACCESS_DENIED", result.ErrorCode);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task CategoryNames_RepositoryFailureKeepsNameAndCardSearchAvailable()
    {
        await using TestDatabase db = new(UserRole.Cashier, categories: new UnavailableCategories());
        var customer = await db.AddCustomerAsync("Test customer");
        await db.AddCardWithIdAsync(customer.Id, 56789);

        var names = await db.Service.GetCategoryNamesAsync();
        Assert.Equal("CUSTOMER_OPERATION_FAILED", names.ErrorCode);
        Assert.Equal(CoreResources.ErrorCustomerOperationFailed, names.ErrorMessage);
        Assert.Null(names.Value);

        var byName = await db.Service.SearchCustomersAsync("Test customer");
        var byCard = await db.Service.SearchCustomersAsync("56789");
        Assert.Equal(customer.Id, Assert.Single(byName.Value!).Id);
        Assert.Equal(customer.Id, Assert.Single(byCard.Value!).Id);
    }

    [Fact]
    public async Task CategoryNames_PropagateCancellation()
    {
        await using TestDatabase db = new(UserRole.Cashier);
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => db.Service.GetCategoryNamesAsync(source.Token));
    }

    // Cashier reads all customers, active customers, searches by name (different case), gets by ID, gets by card, and gets customer cards.
    // Each query returns expected items and search is case-insensitive.
    [Fact]
    public async Task ReadOperations_ReturnAllActiveSearchAndCardOwner()
    {
        await using TestDatabase db = new(UserRole.Cashier);

        // Seed one active customer, one blocked customer, and a card on the active customer.
        Customer active = await db.AddCustomerAsync("Anna Peterson");
        Customer blocked = await db.AddCustomerAsync("Mark", false);
        LoyaltyCard card = new(active.Id, false);
        await db.Cards.AddAsync(card);

        // Run read, search, and lookup operations.
        IReadOnlyList<Customer> all = (await db.Service.GetAllCustomersAsync()).Value!;
        IReadOnlyList<Customer> activeOnly = (await db.Service.GetActiveCustomersAsync()).Value!;
        IReadOnlyList<Customer> search = (await db.Service.SearchCustomersAsync(" aNNa ")).Value!;
        Customer byId = (await db.Service.GetCustomerByIdAsync(blocked.Id)).Value!;
        Customer byCard = (await db.Service.GetCustomerByCardAsync(card.Id)).Value!;
        IReadOnlyList<LoyaltyCard> cards = (await db.Service.GetCustomerCardsAsync(active.Id)).Value!;

        // Check all returned entities and IDs.
        Assert.Equal(2, all.Count);
        Assert.Equal(active.Id, Assert.Single(activeOnly).Id);
        Assert.Equal(active.Id, Assert.Single(search).Id);
        Assert.Equal(blocked.Id, byId.Id);
        Assert.Equal(active.Id, byCard.Id);
        Assert.Equal(card.Id, Assert.Single(cards).Id);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Customer Read Operations Check",
        [
            ("All / Active count", $"{all.Count} / {activeOnly.Count}", "MATCHED OK"),
            ("Search ' aNNa ' ID", Assert.Single(search).Id.ToString(), "FOUND OK"),
            ("By ID / By card", $"{byId.Id} / {byCard.Id}", "MATCHED OK"),
            ("Customer card ID", Assert.Single(cards).Id.ToString(), "FOUND OK")
        ]));
    }

    // Uses the same status texts as the UI resources and distinguishes active from inactive.
    [Fact]
    public async Task SearchCustomers_UsesStatusResources()
    {
        await using TestDatabase db = new(UserRole.Cashier);
        Customer active = await db.AddCustomerAsync("Anna");
        Customer inactive = await db.AddCustomerAsync("Mark", false);

        var activeResult = await db.Service.SearchCustomersAsync(CoreResources.StatusActive);
        var inactiveResult = await db.Service.SearchCustomersAsync(CoreResources.StatusInactive);

        Assert.True(activeResult.IsSuccess, activeResult.ErrorMessage);
        Assert.True(inactiveResult.IsSuccess, inactiveResult.ErrorMessage);
        Assert.Equal(active.Id, Assert.Single(activeResult.Value!).Id);
        Assert.Equal(inactive.Id, Assert.Single(inactiveResult.Value!).Id);

        _output.WriteLine(TestReportTableBuilder.Build("Customer Status Resource Search Check",
        [
            ("Active resource", CoreResources.StatusActive, "FOUND OK"),
            ("Inactive resource", CoreResources.StatusInactive, "FOUND OK"),
            ("Active / inactive ID", $"{active.Id} / {inactive.Id}", "MATCHED OK")
        ]));
    }

    // Cashier requests customer by ID 0 and 999, missing card, cards of missing customer, blank search, and search with no matches.
    // Returns INVALID_INPUT and NOT_FOUND errors; search with no matches returns empty list.
    [Fact]
    public async Task ReadOperations_InvalidAndMissingIdsReturnStructuredErrors()
    {
        await using TestDatabase db = new(UserRole.Cashier);

        // Run invalid and missing ID/search queries.
        OperationResult<Customer> id0 = await db.Service.GetCustomerByIdAsync(0);
        OperationResult<Customer> id999 = await db.Service.GetCustomerByIdAsync(999);
        OperationResult<Customer> card999 = await db.Service.GetCustomerByCardAsync(999);
        OperationResult<IReadOnlyList<LoyaltyCard>> cards999 = await db.Service.GetCustomerCardsAsync(999);
        OperationResult<IReadOnlyList<Customer>> blankSearch = await db.Service.SearchCustomersAsync(" ");
        IReadOnlyList<Customer> noMatch = (await db.Service.SearchCustomersAsync("No match")).Value!;

        // Check structured error codes and empty search result.
        Assert.Equal("INVALID_INPUT", id0.ErrorCode);
        Assert.Equal("NOT_FOUND", id999.ErrorCode);
        Assert.Equal("NOT_FOUND", card999.ErrorCode);
        Assert.Equal("NOT_FOUND", cards999.ErrorCode);
        Assert.Equal("INVALID_INPUT", blankSearch.ErrorCode);
        Assert.Empty(noMatch);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Customer Read Errors Check",
        [
            ("ID 0 / ID 999", $"{id0.ErrorCode} / {id999.ErrorCode}", "MATCHED OK"),
            ("Card 999 / Cards 999", $"{card999.ErrorCode} / {cards999.ErrorCode}", "NOT_FOUND OK"),
            ("Blank search error", blankSearch.ErrorCode ?? "none", "INVALID_INPUT OK"),
            ("No-match search count", noMatch.Count.ToString(), "EMPTY OK")
        ]));
    }

    // ==========================================
    // AUTHORIZATION (Cashier, Manager and logged-out access restrictions)
    // ==========================================

    [Fact]
    public async Task Cashier_CanChangeCardStatusButCannotModifyAccountsOrIssueExtraCards()
    {
        await using TestDatabase db = new(UserRole.Cashier);

        // Seed customer and card, then attempt all manager operations as cashier.
        Customer customer = await db.AddCustomerAsync("Original");
        LoyaltyCard card = new(customer.Id);
        await db.Cards.AddAsync(card);
        customer.CustomerName = "Forbidden";

        OperationResult[] results =
        [
            await db.Service.UpdateCustomerAsync(customer),
            await db.Service.ChangeCategoryAsync(customer.Id, db.SilverId),
            await db.Service.IssueCardAsync(customer.Id),
            await db.Service.SetCustomerActiveStatusAsync(customer.Id, false)
        ];

        // Manager-only operations remain denied.
        Assert.All(results, r => Assert.Equal("ACCESS_DENIED", r.ErrorCode));
        Customer saved = Assert.Single(await db.Customers.GetAllAsync());
        Assert.Equal("Original", saved.CustomerName);
        Assert.Equal(db.BasicId, saved.CategoryId);
        Assert.True(saved.IsActive);
        Assert.True(Assert.Single(await db.Cards.GetAllAsync()).IsActive);

        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();
        int deniedLogs = logs.Count(l => l.ActionType == "ErrorCustomerAccessDenied" && l.EmployeeId == db.EmployeeId);
        Assert.Equal(4, deniedLogs);
        Assert.True((await db.Service.SetCardActiveStatusAsync(card.Id, false)).IsSuccess);
        Assert.False(Assert.Single(await db.Cards.GetAllAsync()).IsActive);
        Assert.True((await db.Service.SetCardActiveStatusAsync(card.Id, true)).IsSuccess);
        Assert.True(Assert.Single(await db.Cards.GetAllAsync()).IsActive);
        var events = await db.Logs.GetAllAsync();
        Assert.Contains(events, e => e.ActionType == "LogCardBlocked" && e.EmployeeId == db.EmployeeId);
        Assert.Contains(events, e => e.ActionType == "LogCardActivated" && e.EmployeeId == db.EmployeeId);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Cashier Cannot Use Manager Operations Check",
        [
            ("Denied operations", results.Length.ToString(), "ACCESS_DENIED OK"),
            ("Customer / Card active", $"{saved.IsActive} / {Assert.Single(await db.Cards.GetAllAsync()).IsActive}", "UNCHANGED OK"),
            ("Access denied logs", deniedLogs.ToString(), "COUNT 4 OK")
        ]));
    }

    // Logged-out user tries to read customers and register a customer.
    // Both fail with ACCESS_DENIED, no customer is created, and logs have no employee ID.
    [Fact]
    public async Task LoggedOut_CannotReadOrRegister()
    {
        await using TestDatabase db = new(null);

        // Attempt read and registration without an authenticated user.
        OperationResult<IReadOnlyList<Customer>> read = await db.Service.GetAllCustomersAsync();
        OperationResult<LoyaltyCard> register = await db.Service.RegisterCustomerAsync("Denied");
        IReadOnlyList<Customer> customers = await db.Customers.GetAllAsync();
        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();

        // Check ACCESS_DENIED, empty customers, and null employee ID in logs.
        Assert.Equal("ACCESS_DENIED", read.ErrorCode);
        Assert.Equal("ACCESS_DENIED", register.ErrorCode);
        Assert.Empty(customers);
        Assert.All(logs, l => Assert.Null(l.EmployeeId));

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Logged Out Access Check",
        [
            ("Read / Register error", $"{read.ErrorCode} / {register.ErrorCode}", "ACCESS_DENIED OK"),
            ("Customers in DB", customers.Count.ToString(), "EMPTY OK"),
            ("Logs employee ID", "null", "UNAUTHENTICATED OK")
        ]));
    }

    // ==========================================
    // MANAGER OPERATIONS (Profile, category, customer status and card management)
    // ==========================================

    // Manager edits profile of a blocked customer while passing another category and 0 bonuses.
    // Only name and birth date change; balance, category, status, and timestamp stay the same;
    // LogCustomerUpdated is logged.
    [Fact]
    public async Task UpdateProfile_PreservesCurrentBalanceCategoryStatusAndTimestamp()
    {
        await using TestDatabase db = new(UserRole.Manager);

        // Create blocked customer with balance 35 and attempt profile edit with extra fields.
        Customer original = await db.AddCustomerAsync("Original", false, 35);
        Customer edited = new(db.SilverId, "Updated", 0, new DateOnly(2000, 1, 1)) { Id = original.Id };
        OperationResult result = await db.Service.UpdateCustomerAsync(edited);

        // Check updated fields and preserved fields, plus audit log.
        Customer saved = Assert.Single(await db.Customers.GetAllAsync());
        Assert.True(result.IsSuccess);
        Assert.Equal("Updated", saved.CustomerName);
        Assert.Equal(new DateOnly(2000, 1, 1), saved.BirthDate);
        Assert.Equal(original.CategoryId, saved.CategoryId);
        Assert.Equal(original.BonusBalance, saved.BonusBalance);
        Assert.Equal(original.TimeStamp, saved.TimeStamp);
        Assert.False(saved.IsActive);

        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();
        Assert.Contains(logs, l => l.ActionType == "LogCustomerUpdated" && l.ObjectId == original.Id);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Update Profile Keeps Other Fields Check",
        [
            ("Name / Birth date", $"{saved.CustomerName} / {saved.BirthDate:yyyy-MM-dd}", "UPDATED OK"),
            ("Category / Balance", $"{saved.CategoryId} / {saved.BonusBalance}", "PRESERVED OK"),
            ("Active status", saved.IsActive.ToString(), "INACTIVE OK"),
            ("LogCustomerUpdated", logs.Any(l => l.ActionType == "LogCustomerUpdated").ToString(), "LOGGED OK")
        ]));
    }

    // Manager changes customer category to missing (999), then to Silver.
    // Missing category fails with CATEGORY_NOT_FOUND; changing to Silver updates only category while keeping name and bonuses.
    [Fact]
    public async Task ChangeCategory_PreservesOtherFieldsAndRejectsMissingCategory()
    {
        await using TestDatabase db = new(UserRole.Manager);

        // Create active customer with 20 bonuses and test invalid then valid category change.
        Customer customer = await db.AddCustomerAsync("Tier", true, 20);
        OperationResult missing = await db.Service.ChangeCategoryAsync(customer.Id, 999);
        OperationResult changed = await db.Service.ChangeCategoryAsync(customer.Id, db.SilverId);

        // Check missing category failure and Silver update with preserved name and balance.
        Customer saved = Assert.Single(await db.Customers.GetAllAsync());
        Assert.Equal("CATEGORY_NOT_FOUND", missing.ErrorCode);
        Assert.True(changed.IsSuccess);
        Assert.Equal(db.SilverId, saved.CategoryId);
        Assert.Equal(20, saved.BonusBalance);
        Assert.Equal("Tier", saved.CustomerName);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Change Customer Category Check",
        [
            ("Missing ID 999 error", missing.ErrorCode ?? "none", "CATEGORY_NOT_FOUND OK"),
            ("Change to Silver", changed.IsSuccess.ToString(), "UPDATED OK"),
            ("Category / Balance", $"{saved.CategoryId} / {saved.BonusBalance}", "PRESERVED OK"),
            ("Customer name", saved.CustomerName, "PRESERVED OK")
        ]));
    }

    // Manager blocks card, blocks customer, unblocks customer, then unblocks card.
    // Customer and card statuses change independently; 4 audit entries are recorded.
    [Fact]
    public async Task Manager_CanBlockAndUnblockCustomerAndCardIndependently()
    {
        await using TestDatabase db = new(UserRole.Manager);

        // Seed customer and active card, then toggle statuses independently.
        Customer customer = await db.AddCustomerAsync("Status");
        LoyaltyCard card = new(customer.Id);
        await db.Cards.AddAsync(card);

        Assert.True((await db.Service.SetCardActiveStatusAsync(card.Id, false)).IsSuccess);
        Assert.True((await db.Service.SetCustomerActiveStatusAsync(customer.Id, false)).IsSuccess);
        Assert.False(Assert.Single(await db.Customers.GetAllAsync()).IsActive);

        Assert.True((await db.Service.SetCustomerActiveStatusAsync(customer.Id, true)).IsSuccess);
        Assert.False(Assert.Single(await db.Cards.GetAllAsync()).IsActive);

        Assert.True((await db.Service.SetCardActiveStatusAsync(card.Id, true)).IsSuccess);
        Assert.True(Assert.Single(await db.Cards.GetAllAsync()).IsActive);

        IReadOnlyList<LogEntry> logs = await db.Logs.GetAllAsync();
        Assert.Equal(4, logs.Count);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Block And Unblock Customer And Card Check",
        [
            ("Customer / Card final active", $"{Assert.Single(await db.Customers.GetAllAsync()).IsActive} / {Assert.Single(await db.Cards.GetAllAsync()).IsActive}", "INDEPENDENT OK"),
            ("Audit entries count", logs.Count.ToString(), "COUNT 4 OK")
        ]));
    }

    // Manager issues two cards to active customer, then a card to inactive and missing customer.
    // Cards get different IDs and belong to customer; inactive gives CUSTOMER_INACTIVE, missing gives NOT_FOUND; DB has 2 cards.
    [Fact]
    public async Task IssueCard_RequiresActiveCustomerAndGeneratesUniqueIds()
    {
        await using TestDatabase db = new(UserRole.Manager);

        // Create active and inactive customers and test card issuance cases.
        Customer customer = await db.AddCustomerAsync("Active");
        Customer inactive = await db.AddCustomerAsync("Inactive", false);

        LoyaltyCard first = (await db.Service.IssueCardAsync(customer.Id)).Value!;
        LoyaltyCard second = (await db.Service.IssueCardAsync(customer.Id)).Value!;
        OperationResult<LoyaltyCard> forInactive = await db.Service.IssueCardAsync(inactive.Id);
        OperationResult<LoyaltyCard> forMissing = await db.Service.IssueCardAsync(999);
        IReadOnlyList<LoyaltyCard> cards = await db.Cards.GetAllAsync();

        // Check unique IDs, ownership, error codes, and total card count.
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(customer.Id, second.CustomerId);
        Assert.Equal("CUSTOMER_INACTIVE", forInactive.ErrorCode);
        Assert.Equal("NOT_FOUND", forMissing.ErrorCode);
        Assert.Equal(2, cards.Count);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Issue Card Rules Check",
        [
            ("Issued card IDs", $"{first.Id} / {second.Id}", "UNIQUE OK"),
            ("Inactive / Missing errors", $"{forInactive.ErrorCode} / {forMissing.ErrorCode}", "REJECTED OK"),
            ("Total cards in DB", cards.Count.ToString(), "COUNT 2 OK")
        ]));
    }

    // ==========================================
    // TRANSACTION AND AUDIT (Cancellation, rollback and post-commit logging)
    // ==========================================

    // Manager registers a customer with an already cancelled token.
    // OperationCanceledException is thrown and neither customer nor card is saved.
    [Fact]
    public async Task Cancellation_PropagatesAndDoesNotWrite()
    {
        await using TestDatabase db = new(UserRole.Manager);

        // Cancel token before calling RegisterCustomerAsync.
        using CancellationTokenSource source = new();
        source.Cancel();

        Exception? error = await Record.ExceptionAsync(
            () => db.Service.RegisterCustomerAsync("Cancelled", cancellationToken: source.Token));
        IReadOnlyList<Customer> customers = await db.Customers.GetAllAsync();
        IReadOnlyList<LoyaltyCard> cards = await db.Cards.GetAllAsync();

        // Check cancellation exception and empty tables.
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Empty(customers);
        Assert.Empty(cards);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Cancelled Registration Check",
        [
            ("Exception type", error?.GetType().Name ?? "none", "CANCELLED OK"),
            ("Customers / Cards", $"{customers.Count} / {cards.Count}", "EMPTY OK")
        ]));
    }

    // Cancels the request after the real card repository inserts a row but before commit.
    // Both database writes must roll back, and the caller must keep its original identity.
    [Fact]
    public async Task Registration_CancelledAfterCardInsert_RollsBackBothRows()
    {
        using CancellationTokenSource source = new();
        await using TestDatabase db = new(UserRole.Cashier, source);
        Customer customer = new(db.BasicId, "Cancelled before commit");
        DateTime originalTimestamp = customer.TimeStamp;

        var error = await Record.ExceptionAsync(
            () => db.Service.RegisterCustomerAsync(customer, source.Token));
        var customers = await db.Customers.GetAllAsync();
        var cards = await db.Cards.GetAllAsync();
        var logs = await db.Logs.GetAllAsync();

        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.True(source.IsCancellationRequested);
        Assert.Empty(customers);
        Assert.Empty(cards);
        Assert.Equal(0, customer.Id);
        Assert.Equal(originalTimestamp, customer.TimeStamp);
        Assert.DoesNotContain(logs, log => log.ActionType == "LogCustomerRegistered" || log.ActionType == "LogCardIssued");

        _output.WriteLine(TestReportTableBuilder.Build("Registration Cancellation Before Commit Check",
        [
            ("Cancellation after insert", source.IsCancellationRequested.ToString(), "CANCELLED OK"),
            ("Exception", error!.GetType().Name, "PROPAGATED OK"),
            ("Customers / Cards", $"{customers.Count} / {cards.Count}", "ROLLED BACK OK"),
            ("Input customer ID", customer.Id.ToString(), "UNCHANGED OK"),
            ("Success audit events", logs.Count(log => log.ActionType == "LogCustomerRegistered" || log.ActionType == "LogCardIssued").ToString(), "NONE OK")
        ]));
    }

    // Adds a trigger breaking LOGS insert and registers a customer.
    // Audit failure after commit does not fail registration; customer and card are saved.
    [Fact]
    public async Task AuditFailure_DoesNotMisreportCommittedRegistration()
    {
        await using TestDatabase db = new(UserRole.Cashier);

        // Add trigger that aborts inserts into LOGS, then register a customer.
        db.Sql("CREATE TRIGGER fail_audit BEFORE INSERT ON LOGS BEGIN SELECT RAISE(ABORT, 'test failure'); END;");
        OperationResult<LoyaltyCard> result = await db.Service.RegisterCustomerAsync("Committed");
        IReadOnlyList<Customer> customers = await db.Customers.GetAllAsync();
        IReadOnlyList<LoyaltyCard> cards = await db.Cards.GetAllAsync();

        // Check registration succeeds and both customer and card are persisted.
        Assert.True(result.IsSuccess);
        Assert.Single(customers);
        Assert.Single(cards);

        // Print summary table for this test.
        _output.WriteLine(TestReportTableBuilder.Build("Audit Failure After Commit Check",
        [
            ("Registration result", result.IsSuccess.ToString(), "SUCCEEDED OK"),
            ("Customers / Cards", $"{customers.Count} / {cards.Count}", "COMMITTED OK")
        ]));
    }

    // ==========================================
    // TEST DATABASE (EF Core migrations, seed entities and real services)
    // ==========================================

    private sealed class TestDatabase : IAsyncDisposable
    {
        private readonly EfTestDatabase _database = new();

        public CustomerRepository Customers { get; }
        public CardRepository Cards { get; }
        public LogRepository Logs { get; }
        public ICustomerService Service { get; }
        public int BasicId { get; } = 10;
        public int SilverId { get; } = 20;
        public int EmployeeId { get; } = 7;

        public TestDatabase(UserRole? role, CancellationTokenSource? cancelAfterCardInsert = null,
            ICategoryRepository? categories = null)
        {
            // Use the real migration rather than the old embedded SQL schema.
            using (var context = _database.Factory.CreateDbContext())
            {
                context.Database.Migrate();

                // Non-default IDs prove that category IDs are not hardcoded.
                context.Categories.AddRange(
                    new CustomerCategory("Basic", 0m, 0) { Id = BasicId },
                    new CustomerCategory("Silver", 0m, 50) { Id = SilverId });
                context.Employees.Add(
                    new Employee("Test", role ?? UserRole.Cashier, "unused-test-hash") { Id = EmployeeId });
                context.SaveChanges();
            }

            Customers = new CustomerRepository(_database.Factory);
            Cards = new CardRepository(_database.Factory);
            Logs = new LogRepository(_database.Factory);

            EmployeeSession session = new();
            if (role.HasValue)
                session.SetCurrentEmployee(new Employee("Test", role.Value) { Id = EmployeeId });

            LogService logService = new(Logs, session);
            AuthService auth = new(new EmployeeRepository(_database.Factory), logService, session);
            ICardRepository serviceCards = cancelAfterCardInsert is null
                ? Cards
                : new CancellingCardRepository(Cards, cancelAfterCardInsert);

            Service = new CustomerService(Customers, serviceCards,
                categories ?? new CategoryRepository(_database.Factory), auth, logService,
                new EfTransactionFactory(_database.Factory));
        }

        // Executes SQL only to inject controlled database failures in tests.
        public void Sql(string sql)
        {
            using var context = _database.Factory.CreateDbContext();
            context.Database.ExecuteSqlRaw(sql);
        }

        // A distinct card number avoids accidental matches on customer IDs and dates.
        public async Task AddCardWithIdAsync(int customerId, int cardId)
        {
            await using var context = _database.Factory.CreateDbContext();
            context.Cards.Add(new LoyaltyCard(customerId) { Id = cardId });
            await context.SaveChangesAsync();
        }

        public async Task RenameInitialCategoryAsync()
        {
            CategoryRepository categories = new(_database.Factory);
            CustomerCategory category = (await categories.GetByIdAsync(BasicId))!;
            category.CategoryName = "General";
            Assert.True(await categories.UpdateAsync(category));
        }

        public async Task RemoveInitialCategoryAsync()
        {
            await using var context = _database.Factory.CreateDbContext();
            CustomerCategory category = await context.Categories.SingleAsync(c => c.Id == BasicId);
            context.Categories.Remove(category);
            await context.SaveChangesAsync();
        }

        // Adds a customer in Basic category directly through the repository.
        public async Task<Customer> AddCustomerAsync(string name, bool active = true, int balance = 0)
        {
            Customer customer = new(BasicId, name, balance, isActive: active);
            await Customers.AddAsync(customer);
            return customer;
        }

        public ValueTask DisposeAsync()
        {
            _database.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class UnavailableCategories : ICategoryRepository
    {
        public Task<IReadOnlyList<CustomerCategory>> GetAllAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Private storage error");

        public Task<CustomerCategory?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> AddAsync(CustomerCategory category, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> UpdateAsync(CustomerCategory category, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    // ==========================================
    // CANCELLATION TEST DOUBLE (Cancels after a real transactional card insert)
    // ==========================================

    private sealed class CancellingCardRepository(ICardRepository inner, CancellationTokenSource source)
        : ICardRepository
    {
        public Task<IReadOnlyList<LoyaltyCard>> GetAllAsync(CancellationToken cancellationToken = default) =>
            inner.GetAllAsync(cancellationToken);

        public Task<LoyaltyCard?> GetByIdAsync(int cardId, CancellationToken cancellationToken = default) =>
            inner.GetByIdAsync(cardId, cancellationToken);

        public Task<IReadOnlyList<LoyaltyCard>> GetByCustomerIdAsync(int customerId, CancellationToken cancellationToken = default) =>
            inner.GetByCustomerIdAsync(customerId, cancellationToken);

        public Task<int> AddAsync(LoyaltyCard card, CancellationToken cancellationToken = default) =>
            inner.AddAsync(card, cancellationToken);

        public async Task<int> AddAsync(LoyaltyCard card, object? transaction, CancellationToken cancellationToken = default)
        {
            // First perform the real database insert using the shared transaction.
            int id = await inner.AddAsync(card, transaction, cancellationToken);
            Assert.True(id > 0);
            source.Cancel();
            return id;
        }

        public Task<int> AddWithExplicitIdAsync(LoyaltyCard card, int explicitId, object transaction,
            CancellationToken cancellationToken = default) =>
            inner.AddWithExplicitIdAsync(card, explicitId, transaction, cancellationToken);

        public Task<bool> SetActiveStatusAsync(int cardId, bool isActive, CancellationToken cancellationToken = default) =>
            inner.SetActiveStatusAsync(cardId, isActive, cancellationToken);
    }
}
