using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;
using Moq;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class CustomersViewModelTests
{
    [Fact]
    public async Task ResumeLiveSearch_FirstOpenLoadsAllCustomers()
    {
        var context = new TestContext();
        var anna = CreateCustomer(1, "Anna Tamm");
        var mark = CreateCustomer(2, "Mark Kask");

        context.Service.Setup(service => service.GetAllCustomersAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { anna, mark }));

        Assert.Empty(context.ViewModel.Customers);
        Assert.Empty(context.ViewModel.SearchQuery);

        context.ViewModel.ResumeLiveSearch();
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, context.ViewModel.Customers.Count);
        Assert.False(context.ViewModel.HasError);
        context.Service.Verify(service => service.GetAllCustomersAsync(
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ResumeLiveSearch_ReopeningRefreshesCustomerBalances()
    {
        var context = new TestContext();
        var original = CreateCustomer(1, "Anna Tamm");
        var updated = new Customer(1, "Anna Tamm", 145, isActive: true)
        {
            Id = 1
        };

        context.Service.SetupSequence(service => service.GetAllCustomersAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { original }))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { updated }));

        context.ViewModel.ResumeLiveSearch();
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(original, Assert.Single(context.ViewModel.Customers));

        context.ViewModel.PauseLiveSearch();
        context.ViewModel.ResumeLiveSearch();
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(updated, Assert.Single(context.ViewModel.Customers));
        Assert.Equal(145, Assert.Single(context.ViewModel.Customers).BonusBalance);
        context.Service.Verify(service => service.GetAllCustomersAsync(
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task ResumeLiveSearch_AlreadyActiveDoesNotDuplicateRequests()
    {
        var context = new TestContext();
        var anna = CreateCustomer(1, "Anna Tamm");

        context.Service.Setup(service => service.GetAllCustomersAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { anna }));

        context.ViewModel.ResumeLiveSearch();
        var initial = context.ViewModel.PendingSearchTask;
        context.ViewModel.ResumeLiveSearch();
        Assert.Same(initial, context.ViewModel.PendingSearchTask);
        await initial.WaitAsync(TimeSpan.FromSeconds(5));

        context.ViewModel.ResumeLiveSearch();
        Assert.Same(initial, context.ViewModel.PendingSearchTask);

        Assert.Same(anna, Assert.Single(context.ViewModel.Customers));
        context.Service.Verify(service => service.GetAllCustomersAsync(
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ResumeLiveSearch_ReopeningPreservesActiveFilter()
    {
        var context = new TestContext();
        var anna = CreateCustomer(1, "Anna Tamm");

        context.Service.Setup(service => service.GetAllCustomersAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { anna }));

        context.Service.Setup(service => service.SearchCustomersAsync(
                "Anna", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { anna }));

        context.ViewModel.ResumeLiveSearch();
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        context.ViewModel.SearchQuery = "Anna";
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        context.ViewModel.PauseLiveSearch();
        context.ViewModel.ResumeLiveSearch();
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Anna", context.ViewModel.SearchQuery);
        Assert.Same(anna, Assert.Single(context.ViewModel.Customers));
        context.Service.Verify(service => service.GetAllCustomersAsync(
            It.IsAny<CancellationToken>()), Times.Once);
        context.Service.Verify(service => service.SearchCustomersAsync(
            "Anna", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task SearchQuery_FiltersThroughCoreWithoutClickingSearch()
    {
        var context = new TestContext();
        var anna = CreateCustomer(1, "Anna Tamm");

        context.Service.Setup(service => service.SearchCustomersAsync(
                "Anna", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { anna }));

        context.ViewModel.SearchQuery = "  Anna  ";
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(anna, Assert.Single(context.ViewModel.Customers));
        Assert.False(context.ViewModel.HasError);
        context.Service.Verify(service => service.SearchCustomersAsync(
            "Anna", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SearchQuery_RapidChangesOnlySearchForLatestQuery()
    {
        var context = new TestContext();
        var mark = CreateCustomer(2, "Mark Kask");

        context.Service.Setup(service => service.SearchCustomersAsync(
                "Mark", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { mark }));

        context.ViewModel.SearchQuery = "M";
        Task first = context.ViewModel.PendingSearchTask;
        context.ViewModel.SearchQuery = "Ma";
        Task second = context.ViewModel.PendingSearchTask;
        context.ViewModel.SearchQuery = "Mark";
        Task latest = context.ViewModel.PendingSearchTask;

        await Task.WhenAll(first, second, latest).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(mark, Assert.Single(context.ViewModel.Customers));
        context.Service.Verify(service => service.SearchCustomersAsync(
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        context.Service.Verify(service => service.SearchCustomersAsync(
            "Mark", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SearchQuery_EmptyValueRestoresAllCustomers()
    {
        var context = new TestContext();
        var anna = CreateCustomer(1, "Anna Tamm");
        var mark = CreateCustomer(2, "Mark Kask");

        context.Service.Setup(service => service.SearchCustomersAsync(
                "Anna", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { anna }));

        context.Service.Setup(service => service.GetAllCustomersAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { anna, mark }));

        context.ViewModel.SearchQuery = "Anna";
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(context.ViewModel.Customers);

        context.ViewModel.SearchQuery = string.Empty;
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, context.ViewModel.Customers.Count);
        context.Service.Verify(service => service.GetAllCustomersAsync(
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SearchCommand_ExecutesImmediatelyAndCancelsScheduledSearch()
    {
        var context = new TestContext();
        var anna = CreateCustomer(1, "Anna Tamm");

        context.Service.Setup(service => service.SearchCustomersAsync(
                "Anna", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { anna }));

        context.ViewModel.SearchQuery = "Anna";
        var scheduled = context.ViewModel.PendingSearchTask;

        Assert.True(context.ViewModel.SearchCommand.CanExecute(null));
        await context.ViewModel.SearchCommand.ExecuteAsync();
        await scheduled.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(anna, Assert.Single(context.ViewModel.Customers));
        context.Service.Verify(service => service.SearchCustomersAsync(
            "Anna", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SearchQuery_ChangedDuringCoreRequest_DiscardsOldResult()
    {
        var context = new TestContext();
        var anna = CreateCustomer(1, "Anna Tamm");
        var mark = CreateCustomer(2, "Mark Kask");

        var started = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var firstResponse =
            new TaskCompletionSource<OperationResult<IReadOnlyList<Customer>>>(
                TaskCreationOptions.RunContinuationsAsynchronously);

        context.Service.Setup(service => service.SearchCustomersAsync(
                "Anna", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                started.TrySetResult(true);
                return firstResponse.Task;
            });

        context.Service.Setup(service => service.SearchCustomersAsync(
                "Mark", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { mark }));

        bool oldResultDisplayed = false;
        context.ViewModel.Customers.CollectionChanged += (_, _) =>
        {
            if (context.ViewModel.Customers.Contains(anna))
                oldResultDisplayed = true;
        };

        context.ViewModel.SearchQuery = "Anna";
        var first = context.ViewModel.PendingSearchTask;

        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(context.ViewModel.IsBusy);

            context.ViewModel.SearchQuery = "Mark";
            var latest = context.ViewModel.PendingSearchTask;

            firstResponse.TrySetResult(
                OperationResult<IReadOnlyList<Customer>>.Success(new[] { anna }));

            await Task.WhenAll(first, latest).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            firstResponse.TrySetResult(
                OperationResult<IReadOnlyList<Customer>>.Success(new[] { anna }));
            await first.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.False(oldResultDisplayed);
        Assert.Same(mark, Assert.Single(context.ViewModel.Customers));
        Assert.False(context.ViewModel.IsBusy);
        context.Service.Verify(service => service.SearchCustomersAsync(
            "Mark", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PauseLiveSearch_CancelsPendingQueryAndResumeRestartsIt()
    {
        var context = new TestContext();
        var mark = CreateCustomer(2, "Mark Kask");

        context.Service.Setup(service => service.SearchCustomersAsync(
                "Mark", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                new[] { mark }));

        context.ViewModel.SearchQuery = "Mark";
        var cancelled = context.ViewModel.PendingSearchTask;
        context.ViewModel.PauseLiveSearch();
        await cancelled.WaitAsync(TimeSpan.FromSeconds(5));

        context.Service.Verify(service => service.SearchCustomersAsync(
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        context.ViewModel.ResumeLiveSearch();
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(mark, Assert.Single(context.ViewModel.Customers));
    }

    [Fact]
    public async Task Logout_CancelsPendingSearchAndClearsQuery()
    {
        var context = new TestContext();

        context.ViewModel.SearchQuery = "Anna";
        var pending = context.ViewModel.PendingSearchTask;

        context.EndSession();
        context.ViewModel.RefreshPermissions();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(context.ViewModel.SearchQuery);
        Assert.Empty(context.ViewModel.Customers);
        Assert.Null(context.ViewModel.SelectedCustomer);
        Assert.False(context.ViewModel.SearchCommand.CanExecute(null));
        context.Service.Verify(service => service.SearchCustomersAsync(
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SearchQuery_NoMatchesDisplaysEmptyState()
    {
        var context = new TestContext();

        context.Service.Setup(service => service.SearchCustomersAsync(
                "not found", It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(
                Array.Empty<Customer>()));

        context.ViewModel.SearchQuery = "not found";
        await context.ViewModel.PendingSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(context.ViewModel.Customers);
        Assert.Equal(CoreResources.MsgNoResults, context.ViewModel.StatusMessage);
        Assert.False(context.ViewModel.HasError);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CustomerStatusChange_PreservesIndividualCards(bool originalStatus)
    {
        var context = new TestContext(UserRole.Manager);
        var original = new Customer(1, "Anna", 20, isActive: originalStatus) { Id = 1 };
        var updated = new Customer(1, "Anna", 20, isActive: !originalStatus) { Id = 1 };
        var active = new LoyaltyCard(1, true) { Id = 101 };
        var blocked = new LoyaltyCard(1, false) { Id = 102 };
        await SelectCustomerWithCardsAsync(context, original, active, blocked);

        var vm = context.ViewModel;
        vm.SelectedCard = blocked;
        var command = originalStatus ? vm.DeactivateCustomerCommand : vm.ActivateCustomerCommand;
        Assert.True(command.CanExecute(null));
        Assert.False((originalStatus ? vm.ActivateCustomerCommand : vm.DeactivateCustomerCommand).CanExecute(null));

        context.Dialogs.Setup(d => d.Confirm(
            originalStatus ? CoreResources.DlgConfirmDeactivateCustomer : CoreResources.DlgConfirmActivateCustomer,
            CoreResources.TitleConfirmation)).Returns(true);
        context.Service.Setup(s => s.SetCustomerActiveStatusAsync(1, !originalStatus,
            It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
        context.Service.Setup(s => s.GetAllCustomersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(new[] { updated }));

        int changes = 0;
        vm.CustomerChanged += (_, _) => changes++;
        await command.ExecuteAsync();

        Assert.Equal(1, changes);
        Assert.Same(updated, vm.SelectedCustomer);
        Assert.Equal(!originalStatus, vm.SelectedCustomer!.IsActive);
        Assert.Equal(2, vm.SelectedCustomerCards.Count);
        Assert.True(vm.SelectedCustomerCards[0].IsActive);
        Assert.False(vm.SelectedCustomerCards[1].IsActive);
        Assert.Same(blocked, vm.SelectedCard);
        Assert.False(vm.HasError);
        context.Service.Verify(s => s.SetCustomerActiveStatusAsync(1, !originalStatus,
            It.IsAny<CancellationToken>()), Times.Once);
        context.Service.Verify(s => s.SetCardActiveStatusAsync(It.IsAny<int>(), It.IsAny<bool>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CardStatusChange_AffectsOnlySelectedCard(bool originalStatus)
    {
        var context = new TestContext(UserRole.Manager);
        // Card state can be managed independently even if the owner is inactive.
        var customer = new Customer(1, "Anna", 20, isActive: false) { Id = 1 };
        var original = new LoyaltyCard(1, originalStatus) { Id = 101 };
        var updated = new LoyaltyCard(1, !originalStatus) { Id = 101 };
        var other = new LoyaltyCard(1, true) { Id = 102 };
        await SelectCustomerWithCardsAsync(context, customer, original, other);
        var vm = context.ViewModel;
        vm.SelectedCard = original;
        var command = originalStatus ? vm.BlockCardCommand : vm.ActivateCardCommand;
        Assert.True(command.CanExecute(null));

        context.Dialogs.Setup(d => d.Confirm(
            originalStatus ? CoreResources.DlgConfirmBlockCard : CoreResources.DlgConfirmActivateCard,
            CoreResources.TitleConfirmation)).Returns(true);
        context.Service.Setup(s => s.SetCardActiveStatusAsync(101, !originalStatus,
            It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
        context.Service.Setup(s => s.GetCustomerCardsAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LoyaltyCard>>.Success(new[] { updated, other }));

        int changes = 0;
        vm.CustomerChanged += (_, _) => changes++;
        await command.ExecuteAsync();

        Assert.Equal(1, changes);
        Assert.Same(updated, vm.SelectedCard);
        Assert.Equal(!originalStatus, vm.SelectedCard!.IsActive);
        Assert.True(other.IsActive);
        Assert.False(vm.SelectedCustomer!.IsActive);
        Assert.False(vm.HasError);
        context.Service.Verify(s => s.SetCardActiveStatusAsync(101, !originalStatus,
            It.IsAny<CancellationToken>()), Times.Once);
        context.Service.Verify(s => s.SetCustomerActiveStatusAsync(It.IsAny<int>(), It.IsAny<bool>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task IssueCard_RefreshesCardsAndSelectsGeneratedNumber()
    {
        var context = new TestContext(UserRole.Manager);
        var customer = CreateCustomer(1, "Anna");
        var first = new LoyaltyCard(1) { Id = 101 };
        var issued = new LoyaltyCard(1) { Id = 345 };
        await SelectCustomerWithCardsAsync(context, customer, first);

        var vm = context.ViewModel;
        context.Dialogs.Setup(d => d.Confirm(CoreResources.DlgConfirmIssueCard,
            CoreResources.TitleConfirmation)).Returns(true);
        context.Service.Setup(s => s.IssueCardAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<LoyaltyCard>.Success(issued));
        context.Service.Setup(s => s.GetCustomerCardsAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LoyaltyCard>>.Success(new[] { first, issued }));

        int changes = 0;
        vm.CustomerChanged += (_, _) => changes++;
        await vm.IssueCardCommand.ExecuteAsync();

        Assert.Equal(1, changes);
        Assert.Equal(2, vm.SelectedCustomerCards.Count);
        Assert.Same(issued, vm.SelectedCard);
        Assert.True(vm.SelectedCard!.IsActive);
        Assert.False(vm.HasError);
        context.Service.Verify(s => s.IssueCardAsync(1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InactiveCustomer_CannotReceiveAdditionalCard()
    {
        var context = new TestContext(UserRole.Manager);
        var customer = new Customer(1, "Anna", 0, isActive: false) { Id = 1 };
        await SelectCustomerWithCardsAsync(context, customer);
        Assert.False(context.ViewModel.IssueCardCommand.CanExecute(null));
        await context.ViewModel.IssueCardCommand.ExecuteAsync();
        context.Service.Verify(s => s.IssueCardAsync(It.IsAny<int>(),
            It.IsAny<CancellationToken>()), Times.Never);
        context.Dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Cashier_CannotManageAccountOrCardStatuses()
    {
        var context = new TestContext();
        var customer = CreateCustomer(1, "Anna");
        var card = new LoyaltyCard(1) { Id = 101 };
        await SelectCustomerWithCardsAsync(context, customer, card);
        var vm = context.ViewModel;
        vm.SelectedCard = card;

        foreach (var command in new[] { vm.EditCustomerCommand, vm.DeactivateCustomerCommand,
            vm.ActivateCustomerCommand, vm.IssueCardCommand, vm.BlockCardCommand, vm.ActivateCardCommand })
        {
            Assert.False(command.CanExecute(null));
            await command.ExecuteAsync();
        }

        Assert.True(vm.AddCustomerCommand.CanExecute(null));
        context.Dialogs.VerifyNoOtherCalls();
        context.Service.Verify(s => s.SetCardActiveStatusAsync(It.IsAny<int>(), It.IsAny<bool>(),
            It.IsAny<CancellationToken>()), Times.Never);
        context.Service.Verify(s => s.SetCustomerActiveStatusAsync(It.IsAny<int>(), It.IsAny<bool>(),
            It.IsAny<CancellationToken>()), Times.Never);
        context.Service.Verify(s => s.IssueCardAsync(It.IsAny<int>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CardSelection_RejectsForeignCardsAndClearsOnCustomerChange()
    {
        var context = new TestContext(UserRole.Manager);
        var customer = CreateCustomer(1, "Anna");
        var card = new LoyaltyCard(1) { Id = 101 };
        await SelectCustomerWithCardsAsync(context, customer, card);
        var vm = context.ViewModel;

        Assert.False(vm.BlockCardCommand.CanExecute(null));
        vm.SelectedCard = new LoyaltyCard(2) { Id = 999 };
        Assert.Null(vm.SelectedCard);

        vm.SelectedCard = card;
        Assert.True(vm.BlockCardCommand.CanExecute(null));
        vm.SelectedCustomer = null;
        Assert.Null(vm.SelectedCard);
        Assert.Empty(vm.SelectedCustomerCards);
        Assert.False(vm.BlockCardCommand.CanExecute(null));
        Assert.False(vm.ActivateCardCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CardBlock_CancelOrFailureDoesNotPublishChange(bool confirm)
    {
        var context = new TestContext(UserRole.Manager);
        var customer = CreateCustomer(1, "Anna");
        var card = new LoyaltyCard(1) { Id = 101 };
        await SelectCustomerWithCardsAsync(context, customer, card);
        var vm = context.ViewModel;
        vm.SelectedCard = card;

        context.Dialogs.Setup(d => d.Confirm(CoreResources.DlgConfirmBlockCard,
            CoreResources.TitleConfirmation)).Returns(confirm);
        if (confirm)
            context.Service.Setup(s => s.SetCardActiveStatusAsync(101, false,
                It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Failure("technical details", "ACCESS_DENIED"));

        int changes = 0;
        vm.CustomerChanged += (_, _) => changes++;
        await vm.BlockCardCommand.ExecuteAsync();

        Assert.Equal(0, changes);
        Assert.Same(card, vm.SelectedCard);
        Assert.True(card.IsActive);
        Assert.Equal(confirm, vm.HasError);
        if (confirm)
            Assert.Equal(CoreResources.ErrorCustomerAccessDenied, vm.ErrorMessage);
        context.Service.Verify(s => s.SetCardActiveStatusAsync(101, false,
            It.IsAny<CancellationToken>()), confirm ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task CommittedChange_IsPublishedEvenWhenRefreshFails()
    {
        var context = new TestContext(UserRole.Manager);
        var customer = CreateCustomer(1, "Anna");
        await SelectCustomerWithCardsAsync(context, customer);
        var vm = context.ViewModel;

        context.Dialogs.Setup(d => d.Confirm(CoreResources.DlgConfirmDeactivateCustomer,
            CoreResources.TitleConfirmation)).Returns(true);
        context.Service.Setup(s => s.SetCustomerActiveStatusAsync(1, false,
            It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
        context.Service.Setup(s => s.GetAllCustomersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Failure("refresh failed"));

        int changes = 0;
        vm.CustomerChanged += (_, _) => changes++;
        await vm.DeactivateCustomerCommand.ExecuteAsync();

        Assert.Equal(1, changes);
        Assert.Equal(CoreResources.MsgSavedSuccessfully, vm.StatusMessage);
        Assert.True(vm.HasError);
    }

    private static async Task SelectCustomerWithCardsAsync(
        TestContext context, Customer customer, params LoyaltyCard[] cards)
    {
        context.Service.Setup(s => s.GetAllCustomersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<Customer>>.Success(new[] { customer }));
        context.Service.Setup(s => s.GetCustomerCardsAsync(customer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<LoyaltyCard>>.Success(cards));
        await context.ViewModel.LoadAsync();
        context.ViewModel.SelectedCustomer = Assert.Single(context.ViewModel.Customers);
        await context.ViewModel.LoadCardsCommand.ExecuteAsync();
        Assert.False(context.ViewModel.HasError);
    }

    private static Customer CreateCustomer(int id, string name)
    {
        return new Customer(1, name, 0, isActive: true) { Id = id };
    }

    private sealed class TestContext
    {
        private Employee? _employee;

        public Mock<ICustomerService> Service { get; } =
            new(MockBehavior.Strict);

        public Mock<IAuthService> Auth { get; } =
            new(MockBehavior.Strict);

        public Mock<ICustomerDialogService> Dialogs { get; } =
            new(MockBehavior.Strict);

        public CustomersViewModel ViewModel { get; }

        public TestContext(UserRole userRole = UserRole.Cashier)
        {
            _employee = new Employee("test_employee", userRole,
                userRole == UserRole.Manager ? "test_password_not_used" : null, true) { Id = 42 };
            Auth.SetupGet(service => service.CurrentEmployee)
                .Returns(() => _employee);

            Auth.Setup(service => service.HasPermission(It.IsAny<UserRole>()))
                .Returns((UserRole role) =>
                    _employee is not null &&
                    (role == UserRole.Cashier || userRole == UserRole.Manager));

            ViewModel = new CustomersViewModel(
                Service.Object, Auth.Object, Dialogs.Object);
        }

        public void EndSession()
        {
            _employee = null;
        }
    }
}
