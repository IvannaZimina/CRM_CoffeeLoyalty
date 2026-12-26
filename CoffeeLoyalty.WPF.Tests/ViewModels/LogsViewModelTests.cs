using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;
using Moq;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class LogsViewModelTests
{
    private static readonly DateTime Day = new(2026, 1, 15);

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        var context = new TestContext();
        Assert.Throws<ArgumentNullException>(() => new LogsViewModel(null!, context.Auth.Object));
        Assert.Throws<ArgumentNullException>(() => new LogsViewModel(context.Service.Object, null!));
    }

    [Fact]
    public void InitialStateContainsAllKnownActionsAndNoRows()
    {
        var vm = new TestContext().ViewModel;
        Assert.Empty(vm.Logs);
        Assert.Null(vm.FromDate);
        Assert.Null(vm.ToDate);
        Assert.Empty(vm.SelectedLogType);
        Assert.False(vm.IsBusy);
        Assert.False(vm.HasError);
        Assert.True(vm.CanViewLogs);
        Assert.True(vm.CanLoadLogs);
        Assert.Equal(CoreResources.LblAllLogActions, vm.AvailableLogTypes[0].DisplayName);
        Assert.Equal(Enum.GetNames<LogActionType>().Length + 1, vm.AvailableLogTypes.Count);
        Assert.All(Enum.GetNames<LogActionType>(), action =>
            Assert.Contains(vm.AvailableLogTypes, option => option.ActionType == action));
    }

    [Fact]
    public void EachKnownActionAppearsOnceAndErrorsAreSeparated()
    {
        var vm = new TestContext().ViewModel;
        Assert.Same(vm.AllActionsOption, vm.SelectedFilter);
        Assert.Null(vm.SelectedCategory);
        Assert.Equal(7, vm.LogActionGroups.Count);
        Assert.Equal(Enum.GetValues<AuditActionCategory>().Where(category => category != AuditActionCategory.Other),
            vm.LogActionGroups.Select(group => group.Display.Category));
        var all = vm.LogActionGroups.SelectMany(group => group.Actions.Concat(group.Errors)).ToArray();
        Assert.Equal(Enum.GetNames<LogActionType>().OrderBy(name => name, StringComparer.Ordinal),
            all.Select(option => option.ActionType).OrderBy(name => name, StringComparer.Ordinal));
        Assert.All(vm.LogActionGroups, group =>
        {
            Assert.Equal(group.Display.Category, group.AllActions.Category);
            Assert.Empty(group.AllActions.ActionType);
            Assert.All(group.Actions, option => Assert.False(option.Presentation.IsError));
            Assert.All(group.Errors, option => Assert.True(option.Presentation.IsError));
            Assert.All(group.Actions.Concat(group.Errors), option =>
            {
                Assert.Null(option.Category);
                Assert.Equal(group.Display.Category, AuditLogPresentation.CategoryForAction(option.ActionType));
            });
        });
        var drinks = Group(vm, AuditActionCategory.Drinks);
        Assert.Equal(4, drinks.Actions.Count);
        Assert.Equal(17, drinks.Errors.Count);
        Assert.True(drinks.HasErrors);
        Assert.False(Group(vm, AuditActionCategory.LoyaltyCards).HasErrors);
    }

    [Fact]
    public async Task SidebarCombinesCategoriesAndActionsWithoutRepeatedReads()
    {
        var context = new TestContext();
        var vm = context.ViewModel;
        var added = Row("DrinkCreated", Day);
        var failed = Row("AddDrinkFailed", Day);
        var login = Row("LogLogin", Day);
        context.All(added, failed, login);
        await vm.LoadAsync();
        var drinks = Group(vm, AuditActionCategory.Drinks);
        await vm.ToggleActionAsync(drinks.AllActions);
        Assert.Equal(new[] { added, failed }, vm.Logs.ToArray());
        await vm.ToggleActionAsync(drinks.Errors.Single(item => item.ActionType == "AddDrinkFailed"));
        Assert.Null(vm.CheckState(drinks.AllActions));
        await vm.ToggleActionAsync(vm.AvailableLogTypes.Single(item => item.ActionType == "LogLogin"));
        Assert.Equal(new[] { added, login }, vm.Logs.ToArray());
        await vm.ToggleActionAsync(vm.AllActionsOption);
        Assert.Equal(3, vm.Logs.Count);
        context.Service.Verify(s => s.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task WholeCategoryUsesOneAuthorizedReadAndIncludesItsErrors()
    {
        var context = new TestContext();
        var vm = context.ViewModel;
        var added = Row("DrinkCreated", Day);
        var failed = Row("AddDrinkFailed", Day);
        var legacy = Row("DrinkCreatedLegacy", Day);
        context.All(added, Row("LogLogin", Day), failed, legacy, Row("drinkcreated", Day));

        vm.SelectedFilter = Group(vm, AuditActionCategory.Drinks).AllActions;
        Assert.Equal(AuditActionCategory.Drinks, vm.SelectedCategory);
        Assert.Empty(vm.SelectedLogType);
        await vm.ApplyFilterCommand.ExecuteAsync();
        Assert.Equal(new[] { added, failed }, vm.Logs.ToArray());
        context.Service.Verify(service => service.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once);
        context.Service.VerifyNoOtherCalls();

        var other = Group(vm, AuditActionCategory.Other);
        Assert.Contains(other.Actions, option => option.ActionType == legacy.ActionType);
        Assert.Contains(other.Actions, option => option.ActionType == "drinkcreated");
        Assert.Equal("All drink actions", vm.SelectedFilter.DisplayName);
    }

    [Fact]
    public async Task CategoryAndDateRangeUseTheExistingBoundedQuery()
    {
        var context = new TestContext();
        var vm = context.ViewModel;
        var included = Row("ErrorPurchaseFailed", Day);
        var last = Row("LogPurchase", Day.AddDays(1).AddTicks(-1));
        context.Service.Setup(service => service.GetByDateRangeAsync(
                ToUtc(Day), ToUtc(Day.AddDays(1)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(last, included, Row("LogLogin", Day),
                Row("LogPurchase", Day.AddDays(1)), Row("LogPurchase", Day.AddTicks(-1))));
        vm.FromDate = Day;
        vm.ToDate = Day;
        vm.SelectedFilter = Group(vm, AuditActionCategory.Purchases).AllActions;
        await vm.ApplyFilterCommand.ExecuteAsync();
        Assert.Equal(new[] { last, included }, vm.Logs.ToArray());
        context.Service.Verify(service => service.GetByDateRangeAsync(
                ToUtc(Day), ToUtc(Day.AddDays(1)), It.IsAny<CancellationToken>()), Times.Once);
        context.Service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenEndedDatesAlsoFilterWholeCategories(bool fromOnly)
    {
        var context = new TestContext();
        var vm = context.ViewModel;
        var newer = Row("LogCardIssued", Day.AddDays(1));
        var same = Row("LogCardBlocked", Day);
        var older = Row("LogCardActivated", Day.AddDays(-1));
        context.All(newer, same, older, Row("LogLogin", Day));
        if (fromOnly)
            vm.FromDate = Day;
        else
            vm.ToDate = Day;
        vm.SelectedFilter = Group(vm, AuditActionCategory.LoyaltyCards).AllActions;
        await vm.LoadLogsCommand.ExecuteAsync();
        Assert.Equal(fromOnly ? new[] { newer, same } : new[] { same, older }, vm.Logs.ToArray());
    }

    [Fact]
    public async Task OtherGroupPreservesExactHistoricalActionsAndClearResetsTheSelection()
    {
        var context = new TestContext();
        var vm = context.ViewModel;
        var legacy = Row("HistoricalCustomEvent", Day);
        var error = Row("ErrorLegacy", Day);
        var login = Row("LogLogin", Day);
        context.All(legacy, login, error);
        await vm.LoadAsync();
        var other = Group(vm, AuditActionCategory.Other);
        Assert.Equal("HistoricalCustomEvent", Assert.Single(other.Actions).ActionType);
        Assert.Equal("ErrorLegacy", Assert.Single(other.Errors).ActionType);

        vm.SelectedFilter = other.AllActions;
        await vm.ApplyFilterCommand.ExecuteAsync();
        Assert.Equal(new[] { legacy, error }, vm.Logs.ToArray());
        vm.SelectedFilter = Assert.Single(other.Errors);
        Assert.Null(vm.SelectedCategory);
        Assert.Equal("ErrorLegacy", vm.SelectedLogType);
        context.Service.Setup(service => service.GetByActionTypeAsync("ErrorLegacy", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(error, legacy, Row("errorlegacy", Day)));
        await vm.ApplyFilterCommand.ExecuteAsync();
        Assert.Same(error, Assert.Single(vm.Logs));
        context.Service.Verify(service => service.GetByActionTypeAsync("ErrorLegacy", It.IsAny<CancellationToken>()), Times.Once);

        vm.SelectedFilter = other.AllActions;
        vm.FromDate = Day;
        await vm.ClearFiltersCommand.ExecuteAsync();
        Assert.Same(vm.AllActionsOption, vm.SelectedFilter);
        Assert.Null(vm.SelectedCategory);
        Assert.Empty(vm.SelectedLogType);
        Assert.Null(vm.FromDate);
        Assert.Equal(new[] { legacy, login, error }, vm.Logs.ToArray());
    }

    [Fact]
    public async Task CategoryEditsInvalidatePendingResultsEvenWhenActionKeyStaysEmpty()
    {
        var context = new TestContext();
        var vm = context.ViewModel;
        var completion = new TaskCompletionSource<OperationResult<IReadOnlyList<LogEntry>>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.Service.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        vm.SelectedFilter = Group(vm, AuditActionCategory.Drinks).AllActions;
        var pending = vm.LoadAsync();
        vm.SelectedFilter = Group(vm, AuditActionCategory.Customers).AllActions;
        Assert.Empty(vm.SelectedLogType);
        completion.SetResult(Ok(Row("DrinkCreated", Day), Row("OldResultLegacy", Day)));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(vm.Logs);
        Assert.Equal(AuditActionCategory.Customers, vm.SelectedCategory);
        Assert.DoesNotContain(vm.LogActionGroups, group => group.Display.Category == AuditActionCategory.Other);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task LoadReturnsRowsInServiceOrderAndKeepsLegacyTypes()
    {
        var context = new TestContext();
        var rows = new[] { Row("HistoricalCustomEvent", Day.AddHours(12)), Row("LogLogin", Day) };
        context.All(rows);
        await context.ViewModel.LoadLogsCommand.ExecuteAsync();
        Assert.Equal(rows, context.ViewModel.Logs.ToArray());
        var historical = Assert.Single(context.ViewModel.AvailableLogTypes,
            option => option.ActionType == "HistoricalCustomEvent");
        Assert.Equal("Historical Custom Event", historical.DisplayName);
        Assert.Equal("HistoricalCustomEvent", historical.Presentation.ActionType);
        Assert.Same(rows[0], context.ViewModel.Logs[0]);
        Assert.Equal("HistoricalCustomEvent", context.ViewModel.Logs[0].ActionType);
        Assert.False(context.ViewModel.HasError);
        Assert.NotEmpty(context.ViewModel.StatusMessage);
        await context.ViewModel.LoadLogsCommand.ExecuteAsync();
        Assert.Single(context.ViewModel.AvailableLogTypes, option => option.ActionType == "HistoricalCustomEvent");
    }

    [Fact]
    public async Task ActionFilterUsesOriginalExactAction()
    {
        var context = new TestContext();
        var exact = Row("DrinkActivated", Day);
        context.Service.Setup(service => service.GetByActionTypeAsync("DrinkActivated", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(exact, Row("DrinkDeactivated", Day), Row("drinkactivated", Day)));
        var filter = Assert.Single(context.ViewModel.AvailableLogTypes,
            option => option.ActionType == "DrinkActivated");
        Assert.Equal("Drink activated", filter.DisplayName);
        context.ViewModel.SelectedLogType = " DrinkActivated ";
        Assert.Equal(filter.ActionType, context.ViewModel.SelectedLogType);
        await context.ViewModel.ApplyFilterCommand.ExecuteAsync();
        Assert.Same(exact, Assert.Single(context.ViewModel.Logs));
        context.Service.Verify(service => service.GetByActionTypeAsync("DrinkActivated", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CombinedFilterIncludesWholeLocalDayAndExcludesNextMidnight()
    {
        var context = new TestContext();
        var last = Row("LogLogin", Day.AddDays(1).AddTicks(-1));
        var first = Row("LogLogin", Day);
        var unspecified = new LogEntry("EMPLOYEES", "LogLogin", "test",
            timeStamp: DateTime.SpecifyKind(ToUtc(Day.AddHours(12)), DateTimeKind.Unspecified));
        context.Service.Setup(service => service.GetByDateRangeAsync(
                ToUtc(Day), ToUtc(Day.AddDays(1)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(Row("LogLogin", Day.AddDays(1)), last, unspecified,
                Row("LogLogout", Day.AddHours(10)), first, Row("LogLogin", Day.AddTicks(-1))));
        context.ViewModel.FromDate = Day.AddHours(3);
        context.ViewModel.ToDate = Day.AddHours(20);
        context.ViewModel.SelectedLogType = "LogLogin";
        await context.ViewModel.ApplyFilterCommand.ExecuteAsync();
        Assert.Equal(new[] { last, unspecified, first }, context.ViewModel.Logs.ToArray());
        context.Service.Verify(service => service.GetByDateRangeAsync(
            ToUtc(Day), ToUtc(Day.AddDays(1)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SingleDateFiltersAreInclusive(bool fromOnly)
    {
        var context = new TestContext();
        var newer = Row("LogLogin", Day.AddDays(1));
        var same = Row("LogLogin", Day.AddHours(15));
        var older = Row("LogLogin", Day.AddDays(-1));
        context.All(newer, same, older);
        if (fromOnly)
            context.ViewModel.FromDate = Day;
        else
            context.ViewModel.ToDate = Day;
        await context.ViewModel.ApplyFilterCommand.ExecuteAsync();
        Assert.Equal(fromOnly ? new[] { newer, same } : new[] { same, older }, context.ViewModel.Logs.ToArray());
    }

    [Fact]
    public async Task OpenEndedDateWithActionUsesActionServiceAndDateFilter()
    {
        var context = new TestContext();
        var match = Row("LogLogin", Day);
        context.Service.Setup(service => service.GetByActionTypeAsync("LogLogin", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(match, Row("LogLogin", Day.AddDays(-1))));
        context.ViewModel.FromDate = Day;
        context.ViewModel.SelectedLogType = "LogLogin";
        await context.ViewModel.ApplyFilterCommand.ExecuteAsync();
        Assert.Same(match, Assert.Single(context.ViewModel.Logs));
    }

    [Fact]
    public async Task InvertedDatesAreRejectedWithoutServiceCall()
    {
        var context = new TestContext();
        context.ViewModel.FromDate = Day.AddDays(1);
        context.ViewModel.ToDate = Day;
        await context.ViewModel.ApplyFilterCommand.ExecuteAsync();
        Assert.True(context.ViewModel.HasError);
        Assert.Equal(CoreResources.ValLogDateRangeInvalid, context.ViewModel.ErrorMessage);
        Assert.Empty(context.ViewModel.Logs);
        Assert.False(context.ViewModel.IsBusy);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EmptyResultsAndClearFiltersReloadAllRows()
    {
        var context = new TestContext();
        var row = Row("LogLogin", Day);
        context.All(row);
        context.Service.Setup(service => service.GetByActionTypeAsync("LogLogout", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok());
        context.ViewModel.FromDate = Day;
        context.ViewModel.SelectedLogType = "LogLogout";
        await context.ViewModel.ApplyFilterCommand.ExecuteAsync();
        Assert.Empty(context.ViewModel.Logs);
        Assert.Equal(CoreResources.MsgNoResults, context.ViewModel.StatusMessage);
        Assert.False(context.ViewModel.HasError);
        await context.ViewModel.ClearFiltersCommand.ExecuteAsync();
        Assert.Null(context.ViewModel.FromDate);
        Assert.Null(context.ViewModel.ToDate);
        Assert.Empty(context.ViewModel.SelectedLogType);
        Assert.Same(row, Assert.Single(context.ViewModel.Logs));
    }

    [Theory]
    [InlineData("ACCESS_DENIED")]
    [InlineData("INVALID_FILTER")]
    [InlineData("LOG_READ_FAILED")]
    [InlineData("UNKNOWN")]
    public async Task ServiceErrorsAreMappedToSafeResources(string code)
    {
        var context = new TestContext();
        context.Service.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LogEntry>>.Failure("private database details", code));
        await context.ViewModel.LoadAsync();
        var expected = code switch
        {
            "ACCESS_DENIED" => CoreResources.LogServiceAccessDenied,
            "INVALID_FILTER" => CoreResources.LogServiceInvalidFilter,
            _ => CoreResources.LogServiceReadFailed
        };
        Assert.Equal(expected, context.ViewModel.ErrorMessage);
        Assert.True(context.ViewModel.HasError);
        Assert.Empty(context.ViewModel.Logs);
        Assert.False(context.ViewModel.IsBusy);
        Assert.True(context.ViewModel.LoadLogsCommand.CanExecute(null));
    }

    [Fact]
    public async Task UnexpectedExceptionsRestoreCommandsAndHideTechnicalDetails()
    {
        var context = new TestContext();
        context.Service.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("private file path"));
        await context.ViewModel.LoadLogsCommand.ExecuteAsync();
        Assert.Equal(CoreResources.LogServiceReadFailed, context.ViewModel.ErrorMessage);
        Assert.False(context.ViewModel.IsBusy);
        Assert.True(context.ViewModel.ApplyFilterCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CashierOrLoggedOutSessionCannotReadAuditData(bool loggedOut)
    {
        var context = new TestContext(UserRole.Cashier);
        if (loggedOut)
            context.EndSession();
        context.ViewModel.RefreshPermissions();
        Assert.False(context.ViewModel.IsManager);
        Assert.False(context.ViewModel.CanViewLogs);
        Assert.False(context.ViewModel.LoadLogsCommand.CanExecute(null));
        Assert.False(context.ViewModel.ApplyFilterCommand.CanExecute(null));
        Assert.False(context.ViewModel.ClearFiltersCommand.CanExecute(null));
        await context.ViewModel.LoadAsync();
        await context.ViewModel.LoadLogsCommand.ExecuteAsync();
        await context.ViewModel.ApplyFilterCommand.ExecuteAsync();
        await context.ViewModel.ClearFiltersCommand.ExecuteAsync();
        Assert.Empty(context.ViewModel.Logs);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task BusyStatePreventsOverlappingRequestsAndNotifiesBindings()
    {
        var context = new TestContext();
        var completion = new TaskCompletionSource<OperationResult<IReadOnlyList<LogEntry>>>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Service.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        var changes = new List<string?>();
        context.ViewModel.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        var pending = context.ViewModel.LoadLogsCommand.ExecuteAsync();
        Assert.True(context.ViewModel.IsBusy);
        Assert.False(context.ViewModel.CanLoadLogs);
        Assert.False(context.ViewModel.ApplyFilterCommand.CanExecute(null));
        Assert.False(context.ViewModel.ClearFiltersCommand.CanExecute(null));
        await context.ViewModel.ApplyFilterCommand.ExecuteAsync();
        await context.ViewModel.ClearFiltersCommand.ExecuteAsync();
        await context.ViewModel.LoadAsync();
        completion.SetResult(Ok(Row("LogLogin", Day)));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        context.Service.Verify(service => service.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(context.ViewModel.IsBusy);
        Assert.True(context.ViewModel.CanLoadLogs);
        Assert.Contains(nameof(LogsViewModel.IsBusy), changes);
        Assert.Contains(nameof(LogsViewModel.CanLoadLogs), changes);
        Assert.Contains(nameof(LogsViewModel.StatusMessage), changes);
    }

    [Fact]
    public async Task LogoutClearsRowsFiltersAndCustomActions()
    {
        var context = new TestContext();
        context.All(Row("LegacyAction", Day));
        await context.ViewModel.LoadAsync();
        context.ViewModel.FromDate = Day;
        context.ViewModel.SelectedFilter = Group(context.ViewModel, AuditActionCategory.Other).AllActions;
        context.EndSession();
        context.ViewModel.RefreshPermissions();
        Assert.Empty(context.ViewModel.Logs);
        Assert.Empty(context.ViewModel.StatusMessage);
        Assert.Empty(context.ViewModel.SelectedLogType);
        Assert.Null(context.ViewModel.FromDate);
        Assert.DoesNotContain(context.ViewModel.AvailableLogTypes, option => option.ActionType == "LegacyAction");
        Assert.DoesNotContain(context.ViewModel.LogActionGroups, group => group.Display.Category == AuditActionCategory.Other);
        Assert.Same(context.ViewModel.AllActionsOption, context.ViewModel.SelectedFilter);
        Assert.Null(context.ViewModel.SelectedCategory);
        Assert.False(context.ViewModel.CanViewLogs);
    }

    [Fact]
    public async Task LateResponseCannotPopulateAnotherSession()
    {
        var context = new TestContext();
        var completion = new TaskCompletionSource<OperationResult<IReadOnlyList<LogEntry>>>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Service.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        var pending = context.ViewModel.LoadAsync();
        context.EndSession();
        context.ViewModel.RefreshPermissions();
        context.StartSession(UserRole.Manager);
        context.ViewModel.RefreshPermissions();
        completion.SetResult(Ok(Row("OldSessionAction", Day)));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(context.ViewModel.Logs);
        Assert.DoesNotContain(context.ViewModel.AvailableLogTypes, option => option.ActionType == "OldSessionAction");
        Assert.True(context.ViewModel.CanLoadLogs);
    }

    [Fact]
    public async Task FiltersEditedDuringLoadDoNotPublishOutdatedRows()
    {
        var context = new TestContext();
        var completion = new TaskCompletionSource<OperationResult<IReadOnlyList<LogEntry>>>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Service.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        var pending = context.ViewModel.LoadAsync();
        context.ViewModel.SelectedLogType = "LogLogout";
        completion.SetResult(Ok(Row("LogLogin", Day)));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(context.ViewModel.Logs);
        Assert.Equal("LogLogout", context.ViewModel.SelectedLogType);
        Assert.False(context.ViewModel.IsBusy);
    }

    private static LogActionFilterGroup Group(LogsViewModel vm, AuditActionCategory category) =>
        Assert.Single(vm.LogActionGroups, group => group.Display.Category == category);

    private static DateTime ToUtc(DateTime local) =>
        DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();

    private static LogEntry Row(string action, DateTime local) =>
        new("EMPLOYEES", action, "Test audit entry", timeStamp: ToUtc(local));

    private static OperationResult<IReadOnlyList<LogEntry>> Ok(params LogEntry[] entries) =>
        OperationResult<IReadOnlyList<LogEntry>>.Success(entries);

    private sealed class TestContext
    {
        private Employee? _employee;
        public Mock<ILogService> Service { get; } = new(MockBehavior.Strict);
        public Mock<IAuthService> Auth { get; } = new(MockBehavior.Strict);
        public LogsViewModel ViewModel { get; }

        public TestContext(UserRole role = UserRole.Manager)
        {
            StartSession(role);
            Auth.SetupGet(service => service.CurrentEmployee).Returns(() => _employee);
            Auth.SetupGet(service => service.IsAuthenticated).Returns(() => _employee is not null);
            Auth.Setup(service => service.HasPermission(UserRole.Manager))
                .Returns(() => _employee?.EmployeeRole == UserRole.Manager);
            ViewModel = new LogsViewModel(Service.Object, Auth.Object);
        }

        public void StartSession(UserRole role)
        {
            _employee = new Employee("test_employee", role,
                role == UserRole.Manager ? "test_password_not_used" : null, true) { Id = 42 };
        }

        public void EndSession() => _employee = null;

        public void All(params LogEntry[] entries) =>
            Service.Setup(service => service.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Ok(entries));
    }
}
