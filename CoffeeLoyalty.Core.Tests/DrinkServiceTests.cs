// Overview of what is checked in this file:
// 1. Returning only active drinks for Cashier on GetAvailableDrinksAsync.
// 2. Denying full menu access (GetAllDrinksAsync) for Cashier with FORBIDDEN and error log.
// 3. Returning both active and inactive drinks for Manager on GetAllDrinksAsync.
// 4. Denying drink creation (AddDrinkAsync) for Cashier without writing to repository.
// 5. Adding a valid drink as Manager with generated ID and info audit log.
// 6. Throwing validation ArgumentException when constructing Drink with invalid fields.
// 7. Updating drink active status as Manager and recording an info audit log.

// command for this file:
// dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --filter "FullyQualifiedName~CoffeeLoyalty.Core.Tests.DrinkServiceTests" --logger "console;verbosity=detailed"

using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

public class DrinkServiceTests(ITestOutputHelper output) // Defines unit test class for DrinkService with test output helper
{
    private readonly ITestOutputHelper _output = output; // Stores xUnit output helper for printing summary tables

    [Fact] // Marks method as an xUnit fact test
    public async Task GetAvailableDrinksAsync_Cashier_ReturnsOnlyActiveDrinks() // Verifies Cashier sees only active drinks in available menu
    {
        FakeDrinkRepository repo = new( // Creates fake drink repository with active and inactive drinks
        [
            new Drink("Espresso", 2.50m, "Coffee", true, null) { Id = 1 }, // Adds active Espresso drink
            new Drink("Seasonal Latte", 4.50m, "Coffee", false, null) { Id = 2 } // Adds inactive Seasonal Latte drink
        ]);

        DrinkService service = new(repo, FakeAuth(UserRole.Cashier), new FakeLogService()); // Creates DrinkService authenticated as Cashier

        OperationResult<IReadOnlyList<Drink>> result = // Calls GetAvailableDrinksAsync under Cashier role
            await service.GetAvailableDrinksAsync(); // Awaits available drinks result

        Assert.True(result.IsSuccess); // Asserts service call succeeded
        Assert.NotNull(result.Value); // Asserts returned drink list is not null
        Assert.Single(result.Value!); // Asserts only one drink was returned
        Assert.Equal("Espresso", result.Value![0].DrinkName); // Asserts the returned drink is Espresso
        Assert.All(result.Value!, drink => Assert.True(drink.IsActive)); // Asserts every returned drink is active

        int activeInSource = 1; // Records count of active drinks in test input
        int inactiveInSource = 1; // Records count of inactive drinks in test input
        int returnedCount = result.Value!.Count; // Captures count of drinks returned by service
        bool allReturnedDrinksActive = result.Value.All(drink => drink.IsActive); // Checks that all returned drinks are active

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Cashier calling GetAvailableDrinksAsync: only active drinks are returned, inactive drinks filtered out", // Explains what this test checks above the table
            [
                ("User role calling available menu", UserRole.Cashier.ToString(), "Cashier role"), // Records caller role
                ("Whether GetAvailableDrinksAsync succeeded", result.IsSuccess.ToString(), "True (call succeeded)"), // Records service success flag
                ("Active drinks seeded in repository", activeInSource.ToString(), "1 active drink (Espresso)"), // Records seeded active drinks
                ("Inactive drinks seeded in repository", inactiveInSource.ToString(), "1 inactive drink (Seasonal Latte)"), // Records seeded inactive drinks
                ("How many drinks were returned to Cashier", returnedCount.ToString(), "1 (inactive excluded)"), // Records returned drink count
                ("Whether all returned drinks are active", allReturnedDrinksActive.ToString(), "True (active only)"), // Records active-only check
                ("Name of the returned available drink", result.Value[0].DrinkName, "Espresso") // Records returned drink name
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task GetAllDrinksAsync_Cashier_DeniedAccess() // Verifies Cashier is denied access to full drink list including inactive items
    {
        FakeDrinkRepository repo = new( // Creates fake drink repository with active and inactive drinks
        [
            new Drink("Espresso", 2.50m, "Coffee", true, null) { Id = 1 }, // Adds active Espresso drink
            new Drink("Archived Tea", 3.00m, "Tea", false, null) { Id = 2 } // Adds inactive Archived Tea drink
        ]);

        FakeLogService logs = new(); // Creates fake log service to capture error entries
        DrinkService service = new(repo, FakeAuth(UserRole.Cashier), logs); // Creates DrinkService authenticated as Cashier

        OperationResult<IReadOnlyList<Drink>> result = // Calls GetAllDrinksAsync under Cashier role
            await service.GetAllDrinksAsync(); // Awaits full drink list result

        Assert.False(result.IsSuccess); // Asserts access was denied
        Assert.Equal("FORBIDDEN", result.ErrorCode); // Asserts FORBIDDEN error code was returned
        Assert.NotEmpty(logs.ErrorEntries); // Asserts an error entry was logged

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Cashier calling GetAllDrinksAsync: full menu access is denied with FORBIDDEN and logged as error", // Explains what this test checks above the table
            [
                ("User role attempting full menu read", UserRole.Cashier.ToString(), "Cashier (Manager required)"), // Records caller role
                ("Whether GetAllDrinksAsync succeeded", result.IsSuccess.ToString(), "False (access denied)"), // Records denied call result
                ("Error code returned for Cashier", result.ErrorCode ?? "none", "FORBIDDEN"), // Records returned error code
                ("Drinks stored in repository", (await repo.GetAllAsync()).Value!.Count.ToString(), "2 drinks untouched"), // Records repository item count
                ("Number of error logs recorded", logs.ErrorEntries.Count.ToString(), ">= 1 error logged"), // Records error log count
                ("Action type recorded in error log", logs.ErrorEntries[0].ActionType, "Error entry recorded") // Records logged action type
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task GetAllDrinksAsync_Manager_ReturnsAllDrinksIncludingInactive() // Verifies Manager receives both active and inactive drinks
    {
        FakeDrinkRepository repo = new( // Creates fake drink repository with active and inactive drinks
        [
            new Drink("Espresso", 2.50m, "Coffee", true, null) { Id = 1 }, // Adds active Espresso drink
            new Drink("Archived Tea", 3.00m, "Tea", false, null) { Id = 2 } // Adds inactive Archived Tea drink
        ]);

        DrinkService service = new(repo, FakeAuth(UserRole.Manager), new FakeLogService()); // Creates DrinkService authenticated as Manager

        OperationResult<IReadOnlyList<Drink>> result = // Calls GetAllDrinksAsync under Manager role
            await service.GetAllDrinksAsync(); // Awaits full drink list result

        Assert.True(result.IsSuccess); // Asserts service call succeeded
        Assert.NotNull(result.Value); // Asserts returned drink list is not null
        Assert.Equal(2, result.Value!.Count); // Asserts both drinks were returned

        int totalCount = result.Value.Count; // Captures total returned drink count
        int activeCount = result.Value.Count(drink => drink.IsActive); // Counts active drinks in result
        int inactiveCount = result.Value.Count(drink => !drink.IsActive); // Counts inactive drinks in result

        Assert.Equal(1, activeCount); // Asserts one active drink is present
        Assert.Equal(1, inactiveCount); // Asserts one inactive drink is present

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Manager calling GetAllDrinksAsync: all drinks returned, including both active and inactive items", // Explains what this test checks above the table
            [
                ("User role calling full menu read", UserRole.Manager.ToString(), "Manager (allowed)"), // Records caller role
                ("Whether GetAllDrinksAsync succeeded", result.IsSuccess.ToString(), "True (call succeeded)"), // Records service success flag
                ("Total drinks returned to Manager", totalCount.ToString(), "2 (active + inactive)"), // Records total drink count
                ("Active drinks included in result", activeCount.ToString(), "1 active drink"), // Records active drink count
                ("Inactive drinks included in result", inactiveCount.ToString(), "1 inactive drink"), // Records inactive drink count
                ("Whether both active and inactive items are present", (totalCount == 2).ToString(), "True (complete menu)") // Records completeness check
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task AddDrinkAsync_Cashier_DeniedWithoutWritingToRepository() // Verifies Cashier cannot add a drink and no repository write happens
    {
        FakeDrinkRepository repo = new(); // Creates empty fake drink repository
        FakeLogService logs = new(); // Creates fake log service to capture error entries

        DrinkService service = new(repo, FakeAuth(UserRole.Cashier), logs); // Creates DrinkService authenticated as Cashier

        OperationResult<Drink> result = await service.AddDrinkAsync( // Attempts to add a new drink as Cashier
            new Drink("Cappuccino", 3.80m, "Coffee", true, null)); // Passes valid Cappuccino drink model

        Assert.False(result.IsSuccess); // Asserts drink creation was denied
        Assert.Equal("FORBIDDEN", result.ErrorCode); // Asserts FORBIDDEN error code was returned
        Assert.Empty(repo.AddedDrinks); // Asserts no drink was added to repository
        Assert.NotEmpty(logs.ErrorEntries); // Asserts an error entry was logged

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Cashier calling AddDrinkAsync: drink creation is denied with FORBIDDEN and nothing is saved", // Explains what this test checks above the table
            [
                ("User role attempting to add drink", UserRole.Cashier.ToString(), "Cashier (Manager required)"), // Records caller role
                ("Drink name passed to AddDrinkAsync", "Cappuccino", "Not saved to repository"), // Records attempted drink name
                ("Drink price passed to AddDrinkAsync", "3.80", "Not saved to repository"), // Records attempted drink price
                ("Whether AddDrinkAsync succeeded", result.IsSuccess.ToString(), "False (access denied)"), // Records denied call result
                ("Error code returned for Cashier", result.ErrorCode ?? "none", "FORBIDDEN"), // Records returned error code
                ("Drinks added to repository", repo.AddedDrinks.Count.ToString(), "0 (no write occurred)"), // Records added drink count
                ("Number of error logs recorded", logs.ErrorEntries.Count.ToString(), ">= 1 error logged"), // Records error log count
                ("Action type recorded in error log", logs.ErrorEntries[0].ActionType, "Error entry recorded") // Records logged action type
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task AddDrinkAsync_ManagerWithValidDrink_AddsAndLogsInfo() // Verifies Manager adds valid drink, gets generated ID, and logs info event
    {
        FakeDrinkRepository repo = new(); // Creates empty fake drink repository
        FakeLogService logs = new(); // Creates fake log service to capture info entries

        DrinkService service = new(repo, FakeAuth(UserRole.Manager), logs); // Creates DrinkService authenticated as Manager

        OperationResult<Drink> result = await service.AddDrinkAsync( // Calls AddDrinkAsync with a valid drink as Manager
            new Drink("Cappuccino", 3.80m, "Coffee", true, null)); // Passes valid Cappuccino drink model

        Assert.True(result.IsSuccess); // Asserts drink creation succeeded
        Assert.NotNull(result.Value); // Asserts returned drink is not null
        Assert.Equal("Cappuccino", result.Value!.DrinkName); // Asserts drink name matches input
        Assert.Equal(3.80m, result.Value.DrinkPrice); // Asserts drink price matches input
        Assert.Single(repo.AddedDrinks); // Asserts one drink was stored in repository
        Assert.NotEmpty(logs.InfoEntries); // Asserts an info entry was logged

        Drink addedDrink = result.Value; // Stores added drink reference
        bool drinkHasGeneratedId = addedDrink.Id > 0; // Checks that a positive ID was assigned

        Assert.True(drinkHasGeneratedId); // Asserts generated ID is greater than zero
        Assert.Equal(addedDrink.Id, repo.AddedDrinks[0].Id); // Asserts returned ID matches repository entry ID

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Manager calling AddDrinkAsync with valid drink: drink is saved with ID and info log is recorded", // Explains what this test checks above the table
            [
                ("User role adding the drink", UserRole.Manager.ToString(), "Manager (allowed)"), // Records caller role
                ("Whether AddDrinkAsync succeeded", result.IsSuccess.ToString(), "True (drink added)"), // Records service success flag
                ("Saved drink name", addedDrink.DrinkName, "Cappuccino"), // Records saved drink name
                ("Saved drink price", addedDrink.DrinkPrice.ToString("0.00"), "3.80"), // Records saved drink price
                ("Saved drink type/category", addedDrink.DrinkType, "Coffee"), // Records saved drink type
                ("Assigned drink ID", addedDrink.Id.ToString(), "Generated ID"), // Records assigned ID
                ("Whether assigned ID is positive (> 0)", drinkHasGeneratedId.ToString(), "True (valid ID)"), // Records ID validity check
                ("Drinks added to repository", repo.AddedDrinks.Count.ToString(), "1 drink saved"), // Records added drink count
                ("Number of info logs recorded", logs.InfoEntries.Count.ToString(), ">= 1 info logged"), // Records info log count
                ("Action type recorded in info log", logs.InfoEntries[0].ActionType, "Info entry recorded") // Records logged action type
            ]));
    }

    [Theory] // Marks method as a parameterized xUnit theory test
    [InlineData("", 3.50, "Coffee")] // Tests empty drink name
    [InlineData("Latte", 0, "Coffee")] // Tests zero drink price
    [InlineData("Latte", -2.00, "Coffee")] // Tests negative drink price
    [InlineData("Latte", 3.50, "")] // Tests empty drink type
    public void Drink_WithInvalidFields_ThrowsValidationException( // Verifies Drink constructor rejects invalid name, price, or type
        string name, // Input drink name under test
        decimal price, // Input drink price under test
        string type) // Input drink type under test
    {
        ArgumentException exception = Assert.ThrowsAny<ArgumentException>(() => // Asserts invalid fields throw an ArgumentException
            new Drink(name, price, type, true, null)); // Attempts to construct Drink with invalid parameters

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Constructing Drink with invalid field values: ArgumentException is thrown and invalid drink is rejected", // Explains what this test checks above the table
            [
                ("Input drink name tested", string.IsNullOrEmpty(name) ? "<empty>" : name, "Checked input"), // Records tested drink name
                ("Input drink price tested", price.ToString("0.00"), "Checked input"), // Records tested drink price
                ("Input drink type tested", string.IsNullOrEmpty(type) ? "<empty>" : type, "Checked input"), // Records tested drink type
                ("Exception thrown by constructor", exception.GetType().Name, "ArgumentException thrown"), // Records thrown exception type
                ("Validation outcome", "Invalid drink rejected", "Rejected as expected") // Records validation outcome
            ]));
    }

    [Fact] // Marks method as an xUnit fact test
    public async Task SetActiveStatusAsync_Manager_UpdatesStatusAndLogsInfo() // Verifies Manager updates drink active status and logs info event
    {
        FakeDrinkRepository repo = new( // Creates fake drink repository with active Mocha drink
        [
            new Drink("Mocha", 4.20m, "Coffee", true, null) { Id = 5 } // Adds active Mocha drink with ID 5
        ]);

        FakeLogService logs = new(); // Creates fake log service to capture info entries
        DrinkService service = new(repo, FakeAuth(UserRole.Manager), logs); // Creates DrinkService authenticated as Manager

        Drink? drinkBeforeUpdate = repo.GetItem(5); // Reads drink with ID 5 before status change
        Assert.NotNull(drinkBeforeUpdate); // Asserts drink exists before update

        bool previousStatus = drinkBeforeUpdate.IsActive; // Captures previous active status

        OperationResult result = await service.SetActiveStatusAsync(5, false); // Deactivates drink with ID 5 as Manager

        Drink? drinkAfterUpdate = repo.GetItem(5); // Reads drink with ID 5 after status change

        Assert.True(result.IsSuccess); // Asserts status update succeeded
        Assert.NotNull(drinkAfterUpdate); // Asserts drink still exists after update
        Assert.False(drinkAfterUpdate.IsActive); // Asserts drink is now inactive
        Assert.NotEmpty(logs.InfoEntries); // Asserts an info entry was logged

        _output.WriteLine(TestReportTableBuilder.Build( // Prints formatted table to test console output
            "Manager calling SetActiveStatusAsync(5, false): Mocha status changes from True to False and info log is recorded", // Explains what this test checks above the table
            [
                ("User role changing drink status", UserRole.Manager.ToString(), "Manager (allowed)"), // Records caller role
                ("Target drink ID updated", "5", "Drink ID 5"), // Records target drink ID
                ("Updated drink name", drinkAfterUpdate.DrinkName, "Mocha"), // Records drink name
                ("Active status before update", previousStatus.ToString(), "True (was active)"), // Records previous status
                ("Requested new active status", "False", "False (deactivate)"), // Records requested status
                ("Whether SetActiveStatusAsync succeeded", result.IsSuccess.ToString(), "True (status updated)"), // Records service success flag
                ("Actual drink active status after update", drinkAfterUpdate.IsActive.ToString(), "False (now inactive)"), // Records actual status after update
                ("Number of info logs recorded", logs.InfoEntries.Count.ToString(), ">= 1 info logged"), // Records info log count
                ("Action type recorded in info log", logs.InfoEntries[0].ActionType, "Info entry recorded") // Records logged action type
            ]));
    }

    private static IAuthService FakeAuth(UserRole? role) => // Creates stub auth service for the given role
        new StubAuthService(role); // Instantiates StubAuthService with role

    private sealed class StubAuthService(UserRole? role) : IAuthService // Stub IAuthService simulating authentication and role permissions
    {
        public bool IsAuthenticated => role.HasValue; // Indicates whether a user role is present

        public UserRole? CurrentRole => role; // Returns configured role

        public Employee? CurrentEmployee => role.HasValue // Builds stub employee when authenticated
            ? new Employee("TestUser", role.Value) // Creates stub employee with configured role
            {
                Id = role.Value == UserRole.Manager ? 2 : 3 // Assigns ID 2 for Manager and 3 for other roles
            }
            : null; // Returns null when unauthenticated

        public string? CurrentSessionId => role.HasValue // Returns session ID when authenticated
            ? "test-session" // Stub session identifier
            : null; // Null when not authenticated

        public Task<OperationResult> LoginAsync( // Stub login method for interface compliance
            string employeeName, // Employee name parameter
            UserRole loginRole, // Login role parameter
            string? password = null, // Optional password parameter
            CancellationToken cancellationToken = default) => // Cancellation token parameter
            Task.FromResult(OperationResult.Success()); // Returns successful OperationResult

        public Task<OperationResult> LogoutAsync( // Stub logout method for interface compliance
            CancellationToken cancellationToken = default) => // Cancellation token parameter
            Task.FromResult(OperationResult.Success()); // Returns successful OperationResult

        public bool HasPermission(UserRole requiredRole) => // Checks whether caller has required role or Manager privileges
            role == UserRole.Manager || // Grants permission to Manager
            (role.HasValue && role.Value == requiredRole); // Grants permission when role matches requiredRole
    }

    private sealed class FakeLogService : ILogService // Fake ILogService storing info and error logs in memory
    {
        public List<(string ObjectType, string ActionType, string Description, int? ObjectId)> // Stores recorded info log tuples
            InfoEntries
        { get; } = []; // Initializes empty info log list

        public List<(string ObjectType, string ActionType, string Description, int? ObjectId)> // Stores recorded error log tuples
            ErrorEntries
        { get; } = []; // Initializes empty error log list

        public Task<OperationResult> LogInfoAsync( // Records an informational log entry in memory
            string objectType, // Logged object type
            string actionType, // Logged action type
            string description, // Logged description
            int? objectId = null, // Optional target object ID
            CancellationToken cancellationToken = default) // Cancellation token parameter
        {
            InfoEntries.Add((objectType, actionType, description, objectId)); // Appends info entry to list

            return Task.FromResult(OperationResult.Success()); // Returns successful OperationResult
        }

        public Task<OperationResult> LogErrorAsync( // Records an error log entry in memory
            string objectType, // Logged object type
            string actionType, // Logged action type
            string description, // Logged description
            int? objectId = null, // Optional target object ID
            CancellationToken cancellationToken = default) // Cancellation token parameter
        {
            ErrorEntries.Add((objectType, actionType, description, objectId)); // Appends error entry to list

            return Task.FromResult(OperationResult.Success()); // Returns successful OperationResult
        }

        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetAllAsync( // Returns empty log list for fake service queries
            CancellationToken cancellationToken = default) => // Cancellation token parameter
            Task.FromResult( // Wraps empty list in OperationResult
                OperationResult<IReadOnlyList<LogEntry>>.Success([])); // Returns empty read-only list

        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByDateRangeAsync( // Returns empty log list for date range queries
            DateTime startDate, // Range start date
            DateTime endDate, // Range end date
            CancellationToken cancellationToken = default) => // Cancellation token parameter
            Task.FromResult( // Wraps empty list in OperationResult
                OperationResult<IReadOnlyList<LogEntry>>.Success([])); // Returns empty read-only list

        public Task<OperationResult<IReadOnlyList<LogEntry>>> GetByActionTypeAsync( // Returns empty log list for action type queries
            string actionType, // Action type filter
            CancellationToken cancellationToken = default) => // Cancellation token parameter
            Task.FromResult( // Wraps empty list in OperationResult
                OperationResult<IReadOnlyList<LogEntry>>.Success([])); // Returns empty read-only list
    }

    private sealed class FakeDrinkRepository(IEnumerable<Drink>? seed = null) // Fake IDrinkRepository backed by an in-memory list
        : IDrinkRepository // Implements IDrinkRepository for testing
    {
        private readonly List<Drink> _items = seed?.ToList() ?? []; // Initializes drink store from optional seed items

        public List<Drink> AddedDrinks { get; } = []; // Tracks drinks added through AddAsync

        public Drink? GetItem(int id) => // Finds a drink in the store by ID
            _items.FirstOrDefault(drink => drink.Id == id); // Returns matching Drink or null

        public Task<OperationResult<IReadOnlyList<Drink>>> GetAllAsync( // Returns all drinks in the fake store
            CancellationToken cancellationToken = default) => // Cancellation token parameter
            Task.FromResult( // Wraps drink list in OperationResult
                OperationResult<IReadOnlyList<Drink>>.Success( // Returns success result
                    _items.AsReadOnly())); // Exposes store as read-only list

        public Task<OperationResult<IReadOnlyList<Drink>>> GetAvailableAsync( // Returns only active drinks from the fake store
            CancellationToken cancellationToken = default) => // Cancellation token parameter
            Task.FromResult( // Wraps active drinks in OperationResult
                OperationResult<IReadOnlyList<Drink>>.Success( // Returns success result
                    _items // Queries stored drinks
                        .Where(drink => drink.IsActive) // Filters for active drinks only
                        .ToList() // Materializes filtered list
                        .AsReadOnly())); // Exposes as read-only list

        public Task<OperationResult<Drink>> GetByIdAsync( // Looks up a drink by ID in the fake store
            int drinkId, // Target drink ID
            CancellationToken cancellationToken = default) // Cancellation token parameter
        {
            Drink? item = GetItem(drinkId); // Searches store for matching ID

            return Task.FromResult(item is not null // Returns found drink or NOT_FOUND failure
                ? OperationResult<Drink>.Success(item) // Returns matching drink
                : OperationResult<Drink>.Failure("Not found", "NOT_FOUND")); // Returns NOT_FOUND error
        }

        public Task<OperationResult<Drink>> AddAsync( // Adds a drink without an external transaction
            Drink drink, // Drink entity to add
            CancellationToken cancellationToken = default) => // Cancellation token parameter
            AddAsync(drink, null, cancellationToken); // Delegates to transactional AddAsync overload

        public Task<OperationResult<Drink>> AddAsync( // Adds a drink to the fake store and assigns a synthetic ID if needed
            Drink drink, // Drink entity to add
            object? transaction, // Optional transaction object
            CancellationToken cancellationToken = default) // Cancellation token parameter
        {
            if (drink.Id <= 0) // Assigns next synthetic ID when ID is not set
            {
                drink.Id = (_items.Count == 0 ? 0 : _items.Max(item => item.Id)) + 1; // Computes next sequential ID
            }

            _items.Add(drink); // Adds drink to main store
            AddedDrinks.Add(drink); // Records drink in AddedDrinks list

            return Task.FromResult(OperationResult<Drink>.Success(drink)); // Returns added drink in success result
        }

        public Task<OperationResult> UpdateAsync( // Updates an existing drink in the fake store
            Drink drink, // Updated drink entity
            CancellationToken cancellationToken = default) // Cancellation token parameter
        {
            int index = _items.FindIndex(item => item.Id == drink.Id); // Finds index of drink with matching ID

            if (index < 0) // Returns failure if drink does not exist
            {
                return Task.FromResult( // Wraps failure in completed Task
                    OperationResult.Failure("Not found", "NOT_FOUND")); // Returns NOT_FOUND error
            }

            _items[index] = drink; // Replaces drink at found index

            return Task.FromResult(OperationResult.Success()); // Returns success result
        }

        public Task<OperationResult> SetActiveStatusAsync( // Updates active status of a drink in the fake store
            int drinkId, // Target drink ID
            bool isActive, // New active status
            CancellationToken cancellationToken = default) // Cancellation token parameter
        {
            Drink? item = GetItem(drinkId); // Finds drink by ID

            if (item is null) // Returns failure if drink does not exist
            {
                return Task.FromResult( // Wraps failure in completed Task
                    OperationResult.Failure("Not found", "NOT_FOUND")); // Returns NOT_FOUND error
            }

            item.IsActive = isActive; // Updates drink active flag

            return Task.FromResult(OperationResult.Success()); // Returns success result
        }
    }
}
