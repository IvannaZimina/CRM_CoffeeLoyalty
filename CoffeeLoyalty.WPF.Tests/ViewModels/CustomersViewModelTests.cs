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

    private static Customer CreateCustomer(int id, string name)
    {
        return new Customer(1, name, 0, isActive: true) { Id = id };
    }

    private sealed class TestContext
    {
        private Employee? _employee = new Employee(
            "test_employee", UserRole.Cashier, null, true)
        { Id = 42 };

        public Mock<ICustomerService> Service { get; } =
            new(MockBehavior.Strict);

        public Mock<IAuthService> Auth { get; } =
            new(MockBehavior.Strict);

        public Mock<ICustomerDialogService> Dialogs { get; } =
            new(MockBehavior.Strict);

        public CustomersViewModel ViewModel { get; }

        public TestContext()
        {
            Auth.SetupGet(service => service.CurrentEmployee)
                .Returns(() => _employee);

            Auth.Setup(service => service.HasPermission(It.IsAny<UserRole>()))
                .Returns((UserRole role) =>
                    _employee is not null && role == UserRole.Cashier);

            ViewModel = new CustomersViewModel(
                Service.Object, Auth.Object, Dialogs.Object);
        }

        public void EndSession()
        {
            _employee = null;
        }
    }
}
