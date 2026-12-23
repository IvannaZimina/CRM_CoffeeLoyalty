using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Repositories;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;
using Moq;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class MainViewModelTests
{
    // ==========================================
    // INITIAL NAVIGATION
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public void Constructor_SelectsPosByDefault(UserRole role)
    {
        // Arrange & Act
        var context = CreateContext(role);

        // Assert
        Assert.Equal(
            NavigationSection.Pos,
            context.ViewModel.SelectedSection);

        Assert.IsType<SectionPlaceholderViewModel>(
            context.ViewModel.CurrentViewModel);

        Assert.True(context.ViewModel.CanAccessPos);
        Assert.True(context.ViewModel.IsShellEnabled);
    }

    // ==========================================
    // CASHIER NAVIGATION PERMISSIONS
    // ==========================================

    [Fact]
    public void Cashier_CanAccessPosAndCustomersOnly()
    {
        // Arrange
        var context = CreateContext(UserRole.Cashier);
        var viewModel = context.ViewModel;

        // Assert
        Assert.True(viewModel.IsCashier);
        Assert.False(viewModel.IsManager);

        Assert.True(viewModel.CanAccessPos);
        Assert.True(viewModel.CanAccessCustomers);

        Assert.False(viewModel.CanAccessDrinks);
        Assert.False(viewModel.CanAccessLogs);
        Assert.False(viewModel.CanAccessImportExport);
        Assert.False(viewModel.CanAccessSettings);
    }

    [Theory]
    [InlineData(NavigationSection.Drinks)]
    [InlineData(NavigationSection.Logs)]
    [InlineData(NavigationSection.ImportExport)]
    [InlineData(NavigationSection.Settings)]
    public void Cashier_CannotNavigateToRestrictedSection(
        NavigationSection restrictedSection)
    {
        // Arrange
        var context = CreateContext(UserRole.Cashier);
        var viewModel = context.ViewModel;

        viewModel.SelectedSection = NavigationSection.Customers;

        var originalSection = viewModel.SelectedSection;
        var originalViewModel = viewModel.CurrentViewModel;

        // Act
        viewModel.SelectedSection = restrictedSection;

        // Assert
        Assert.False(
            viewModel.CanNavigate(restrictedSection));

        Assert.Equal(
            originalSection,
            viewModel.SelectedSection);

        Assert.Same(
            originalViewModel,
            viewModel.CurrentViewModel);
    }

    // ==========================================
    // MANAGER NAVIGATION PERMISSIONS
    // ==========================================

    [Fact]
    public void Manager_CanAccessAllSections()
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        // Assert
        Assert.True(viewModel.IsManager);
        Assert.False(viewModel.IsCashier);

        Assert.True(viewModel.CanAccessPos);
        Assert.True(viewModel.CanAccessCustomers);
        Assert.True(viewModel.CanAccessDrinks);
        Assert.True(viewModel.CanAccessLogs);
        Assert.True(viewModel.CanAccessImportExport);
        Assert.True(viewModel.CanAccessSettings);
    }

    [Theory]
    [InlineData(NavigationSection.Pos)]
    [InlineData(NavigationSection.Customers)]
    [InlineData(NavigationSection.Drinks)]
    [InlineData(NavigationSection.Logs)]
    [InlineData(NavigationSection.ImportExport)]
    [InlineData(NavigationSection.Settings)]
    public void Manager_CanNavigateToEverySection(
        NavigationSection section)
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        // Act
        viewModel.SelectedSection = section;

        // Assert
        Assert.True(viewModel.CanNavigate(section));

        Assert.Equal(
            section,
            viewModel.SelectedSection);

        Assert.NotNull(viewModel.CurrentViewModel);
    }

    // ==========================================
    // EXISTING CUSTOMERS INTEGRATION
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public void CustomersNavigation_ReusesExistingViewModel(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);
        var viewModel = context.ViewModel;

        // Act
        viewModel.SelectedSection = NavigationSection.Customers;

        // Assert
        Assert.Same(
            context.CustomersViewModel,
            viewModel.CurrentViewModel);

        // Navigate away and return.

        viewModel.SelectedSection = NavigationSection.Pos;
        viewModel.SelectedSection = NavigationSection.Customers;

        Assert.Same(
            context.CustomersViewModel,
            viewModel.CurrentViewModel);
    }

    // ==========================================
    // PROPERTY CHANGE NOTIFICATIONS
    // ==========================================

    [Fact]
    public void Navigation_RaisesRequiredPropertyNotifications()
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        var changedProperties = new List<string?>();

        viewModel.PropertyChanged += (_, args) =>
            changedProperties.Add(args.PropertyName);

        // Act
        viewModel.SelectedSection = NavigationSection.Customers;

        // Assert
        Assert.Contains(
            nameof(MainViewModel.SelectedSection),
            changedProperties);

        Assert.Contains(
            nameof(MainViewModel.CurrentViewModel),
            changedProperties);

        Assert.Contains(
            nameof(MainViewModel.ActiveSectionTitle),
            changedProperties);
    }

    // ==========================================
    // EMPLOYEE SESSION INFORMATION
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier, "Cashier")]
    [InlineData(UserRole.Manager, "Manager")]
    public void MainViewModel_ExposesEmployeeInformation(
        UserRole role,
        string expectedRole)
    {
        // Arrange
        var context = CreateContext(role);

        // Assert
        Assert.Equal(
            "test_employee",
            context.ViewModel.CurrentEmployeeName);

        Assert.Equal(
            expectedRole,
            context.ViewModel.CurrentRoleDisplay);

        Assert.True(context.AuthService.IsAuthenticated);
    }

    // ==========================================
    // INVALID NAVIGATION
    // ==========================================

    [Fact]
    public void Navigation_RejectsInvalidSection()
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        var originalViewModel = viewModel.CurrentViewModel;

        var invalidSection = (NavigationSection)999;

        // Act
        viewModel.SelectedSection = invalidSection;

        // Assert
        Assert.False(viewModel.CanNavigate(invalidSection));

        Assert.Equal(
            NavigationSection.Pos,
            viewModel.SelectedSection);

        Assert.Same(
            originalViewModel,
            viewModel.CurrentViewModel);
    }

    // ==========================================
    // LOGOUT AND SESSION CLEANUP
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_ClearsRealCoreSession(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);
        var viewModel = context.ViewModel;

        viewModel.SelectedSection = NavigationSection.Customers;

        Assert.True(context.Session.IsAuthenticated);
        Assert.NotNull(context.Session.CurrentEmployee);

        // Act
        await viewModel.LogoutCommand.ExecuteAsync();

        // Assert: real Core session.

        Assert.False(context.Session.IsAuthenticated);
        Assert.Null(context.Session.CurrentEmployee);
        Assert.Null(context.Session.CurrentRole);

        // Assert: authentication service.

        Assert.False(context.AuthService.IsAuthenticated);
        Assert.Null(context.AuthService.CurrentEmployee);
        Assert.Null(context.AuthService.CurrentRole);

        // Assert: presentation state.

        Assert.False(viewModel.IsCashier);
        Assert.False(viewModel.IsManager);
        Assert.False(viewModel.IsShellEnabled);
        Assert.False(viewModel.IsLoggingOut);

        Assert.Empty(viewModel.CurrentEmployeeName);
        Assert.Empty(viewModel.CurrentRoleDisplay);

        Assert.Equal(
            NavigationSection.Pos,
            viewModel.SelectedSection);

        Assert.IsType<SectionPlaceholderViewModel>(
            viewModel.CurrentViewModel);

        Assert.False(
            viewModel.LogoutCommand.CanExecute(null));
    }

    // ==========================================
    // NAVIGATION AFTER LOGOUT
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_RevokesAllNavigationAccess(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);
        var viewModel = context.ViewModel;

        // Act
        await viewModel.LogoutCommand.ExecuteAsync();

        // Assert
        Assert.False(viewModel.CanAccessPos);
        Assert.False(viewModel.CanAccessCustomers);
        Assert.False(viewModel.CanAccessDrinks);
        Assert.False(viewModel.CanAccessLogs);
        Assert.False(viewModel.CanAccessImportExport);
        Assert.False(viewModel.CanAccessSettings);

        var currentViewModel = viewModel.CurrentViewModel;

        foreach (var section in Enum.GetValues<NavigationSection>())
        {
            Assert.False(viewModel.CanNavigate(section));

            viewModel.SelectedSection = section;

            Assert.Equal(
                NavigationSection.Pos,
                viewModel.SelectedSection);

            Assert.Same(
                currentViewModel,
                viewModel.CurrentViewModel);
        }
    }

    // ==========================================
    // LOGOUT SUCCESS EVENT
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_RaisesEventAfterSessionCleanup(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);
        var viewModel = context.ViewModel;

        int eventCount = 0;
        bool sessionClearedWhenEventRaised = false;

        viewModel.LogoutSucceeded += (_, _) =>
        {
            eventCount++;

            sessionClearedWhenEventRaised =
                !context.Session.IsAuthenticated &&
                context.Session.CurrentEmployee is null &&
                context.Session.CurrentRole is null;
        };

        // Act
        await viewModel.LogoutCommand.ExecuteAsync();

        // Assert
        Assert.Equal(1, eventCount);
        Assert.True(sessionClearedWhenEventRaised);
    }

    // ==========================================
    // LOGOUT AUDIT LOGGING
    // ==========================================

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(UserRole.Manager)]
    public async Task LogoutCommand_RequestsAuditLogging(
        UserRole role)
    {
        // Arrange
        var context = CreateContext(role);

        // Act
        await context.ViewModel.LogoutCommand.ExecuteAsync();

        // Assert
        context.LogService.Verify(
            service => service.LogInfoAsync(
                "EMPLOYEES",
                LogActionType.LogLogout.ToString(),
                It.IsAny<string>(),
                1,
                It.IsAny<CancellationToken>()),
            Times.Once);

        Assert.False(context.Session.IsAuthenticated);
    }

    // ==========================================
    // REPEATED LOGOUT
    // ==========================================

    [Fact]
    public async Task LogoutCommand_CannotExecuteTwice()
    {
        // Arrange
        var context = CreateContext(UserRole.Manager);
        var viewModel = context.ViewModel;

        int eventCount = 0;

        viewModel.LogoutSucceeded += (_, _) => eventCount++;

        // Act
        await viewModel.LogoutCommand.ExecuteAsync();
        await viewModel.LogoutCommand.ExecuteAsync();

        // Assert
        Assert.Equal(1, eventCount);

        Assert.False(context.Session.IsAuthenticated);

        Assert.False(
            viewModel.LogoutCommand.CanExecute(null));
    }

    // ==========================================
    // TEST CONTEXT
    // ==========================================

    private static TestContext CreateContext(UserRole role)
    {
        // Use the real Core session.

        var session = new EmployeeSession();

        var employee = new Employee(
            "test_employee",
            role,
            role == UserRole.Manager ? "test_password_not_used" : null,
            true)
        {
            Id = 1
        };

        // Arrange an already authenticated employee.
        // Password verification is not part of these tests.

        session.SetCurrentEmployee(employee);

        // Replace external dependencies.

        var employeeRepository =
            new Mock<IEmployeeRepository>(MockBehavior.Strict);

        var logService =
            new Mock<ILogService>();

        var customerService =
            new Mock<ICustomerService>(MockBehavior.Strict);

        var customerDialogService =
            new Mock<ICustomerDialogService>(MockBehavior.Strict);

        // Use the real Core authentication service.

        var authService = new AuthService(
            employeeRepository.Object,
            logService.Object,
            session);

        // Use the real CustomersViewModel.

        var customersViewModel = new CustomersViewModel(
            customerService.Object,
            authService,
            customerDialogService.Object);

        // Use the real MainViewModel.

        var mainViewModel = new MainViewModel(
            authService,
            customersViewModel);

        return new TestContext(
            mainViewModel,
            customersViewModel,
            authService,
            session,
            logService);
    }

    private sealed record TestContext(
        MainViewModel ViewModel,
        CustomersViewModel CustomersViewModel,
        AuthService AuthService,
        EmployeeSession Session,
        Mock<ILogService> LogService);
}