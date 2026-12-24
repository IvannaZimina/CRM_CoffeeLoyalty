using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.Core.Services;
using CoffeeLoyalty.Infrastructure.Data;
using CoffeeLoyalty.Infrastructure.Repositories;
using CoffeeLoyalty.WPF.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class ImportExportViewModelTests
{
    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        using var context = new TestContext();
        Assert.Throws<ArgumentNullException>(() => new ImportExportViewModel(null!, context.Auth.Object));
        Assert.Throws<ArgumentNullException>(() => new ImportExportViewModel(context.Service.Object, null!));
    }

    [Fact]
    public void InitialStateRequiresPathsAndHasNoFeedback()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        Assert.True(vm.IsManager);
        Assert.True(vm.CanImportExport);
        Assert.True(vm.CanSelectFiles);
        Assert.Null(vm.ExportFilePath);
        Assert.Null(vm.ImportFilePath);
        Assert.False(vm.IsBusy);
        Assert.False(vm.HasError);
        Assert.False(vm.HasWarning);
        Assert.Empty(vm.StatusMessage);
        Assert.Empty(vm.ResultSummary);
        Assert.False(vm.ExportCommand.CanExecute(null));
        Assert.False(vm.ValidateImportCommand.CanExecute(null));
        Assert.False(vm.ImportCommand.CanExecute(null));
    }

    [Fact]
    public void PathChangesNotifyBindingsAndUpdateOnlyRelevantCommands()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        var changes = new List<string?>();
        int commandChanges = 0;
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        vm.ExportCommand.CanExecuteChanged += (_, _) => commandChanges++;
        vm.ImportCommand.CanExecuteChanged += (_, _) => commandChanges++;

        vm.ExportFilePath = context.ExportPath;
        Assert.True(vm.ExportCommand.CanExecute(null));
        Assert.False(vm.ImportCommand.CanExecute(null));
        vm.ImportFilePath = context.ImportPath;
        Assert.True(vm.ValidateImportCommand.CanExecute(null));
        Assert.True(vm.ImportCommand.CanExecute(null));
        vm.ExportFilePath = " ";
        Assert.False(vm.ExportCommand.CanExecute(null));
        Assert.True(vm.ImportCommand.CanExecute(null));

        Assert.Contains(nameof(vm.ExportFilePath), changes);
        Assert.Contains(nameof(vm.ImportFilePath), changes);
        Assert.Contains(nameof(vm.CanExport), changes);
        Assert.Contains(nameof(vm.CanImport), changes);
        Assert.True(commandChanges > 0);
    }

    [Theory]
    [InlineData(UserRole.Cashier)]
    [InlineData(null)]
    public async Task RestrictedSessionsCannotExecuteAnyTransfer(UserRole? role)
    {
        using var context = new TestContext(role);
        var vm = context.ViewModel;
        vm.ExportFilePath = context.ExportPath;
        vm.ImportFilePath = context.ImportPath;
        Assert.False(vm.IsManager);
        Assert.False(vm.CanImportExport);
        Assert.False(vm.CanSelectFiles);
        Assert.Null(vm.ExportFilePath);
        Assert.Null(vm.ImportFilePath);
        Assert.False(vm.ExportCommand.CanExecute(null));
        Assert.False(vm.ValidateImportCommand.CanExecute(null));
        Assert.False(vm.ImportCommand.CanExecute(null));

        await vm.ExportCommand.ExecuteAsync();
        await vm.ValidateImportCommand.ExecuteAsync();
        await vm.ImportCommand.ExecuteAsync();
        await vm.ExportAsync();
        Assert.Equal(CoreResources.ErrorJsonTransferAccessDenied, vm.ErrorMessage);
        await vm.ValidateImportAsync();
        await vm.ImportAsync();
        Assert.True(vm.HasError);
        context.Service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task EmptyPathsAreRejectedEvenWithDirectInvocation(string? path)
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ExportFilePath = path;
        vm.ImportFilePath = path;
        Assert.False(vm.ExportCommand.CanExecute(null));
        Assert.False(vm.ValidateImportCommand.CanExecute(null));
        Assert.False(vm.ImportCommand.CanExecute(null));

        await vm.ExportAsync();
        Assert.Equal(CoreResources.ErrorJsonPathEmpty, vm.ErrorMessage);
        await vm.ValidateImportAsync();
        Assert.Equal(CoreResources.ErrorJsonPathEmpty, vm.ErrorMessage);
        await vm.ImportAsync();
        Assert.Equal(CoreResources.ErrorJsonPathEmpty, vm.ErrorMessage);
        Assert.False(vm.IsBusy);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task WrongExtensionIsRejectedByAllThreeOperations()
    {
        using var context = new TestContext();
        string path = Path.Combine(context.DirectoryPath, "data.txt");
        await File.WriteAllTextAsync(path, "{}");
        var vm = context.ViewModel;
        vm.ExportFilePath = path;
        vm.ImportFilePath = path;

        await vm.ExportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.ErrorJsonFileExtension, vm.ErrorMessage);
        await vm.ValidateImportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.ErrorJsonFileExtension, vm.ErrorMessage);
        await vm.ImportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.ErrorJsonFileExtension, vm.ErrorMessage);
        context.Service.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("invalid|file.json")]
    [InlineData("NUL.json")]
    public async Task InvalidExportFilenameIsRejectedBeforeService(string name)
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ExportFilePath = Path.Combine(context.DirectoryPath, name);
        await vm.ExportCommand.ExecuteAsync();
        Assert.True(vm.HasError);
        Assert.False(vm.IsBusy);
        Assert.Empty(vm.StatusMessage);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MissingExportDirectoryIsRejectedWithoutCreatingIt()
    {
        using var context = new TestContext();
        string missing = Path.Combine(context.DirectoryPath, "missing");
        context.ViewModel.ExportFilePath = Path.Combine(missing, "output.json");
        await context.ViewModel.ExportCommand.ExecuteAsync();

        Assert.Equal(CoreResources.ErrorJsonExportDirectoryNotFound, context.ViewModel.ErrorMessage);
        Assert.False(Directory.Exists(missing));
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExportDestinationCannotBeADirectory()
    {
        using var context = new TestContext();
        string directory = Path.Combine(context.DirectoryPath, "folder.json");
        Directory.CreateDirectory(directory);
        context.ViewModel.ExportFilePath = directory;
        await context.ViewModel.ExportAsync();
        Assert.Equal(CoreResources.ErrorJsonExportInvalidPath, context.ViewModel.ErrorMessage);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MissingImportFileIsRejectedByPreviewAndImport()
    {
        using var context = new TestContext();
        File.Delete(context.ImportPath);
        var vm = context.ViewModel;
        vm.ImportFilePath = context.ImportPath;
        await vm.ValidateImportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.ErrorJsonFileNotFound, vm.ErrorMessage);
        await vm.ImportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.ErrorJsonFileNotFound, vm.ErrorMessage);
        Assert.False(vm.IsBusy);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExportPassesSelectedPathAndReportsRecordCount()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        // Uppercase extensions are accepted, and surrounding entry whitespace is normalized.
        string path = Path.Combine(context.DirectoryPath, "export.JSON");
        vm.ExportFilePath = " " + path + " ";
        context.Service.Setup(s => s.ExportToJsonAsync(path, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<int>.Success(17));

        await vm.ExportCommand.ExecuteAsync();

        Assert.Equal(CoreResources.MsgDataExported, vm.StatusMessage);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, CoreResources.MsgJsonRecordsExported, 17), vm.ResultSummary);
        Assert.False(vm.HasError);
        Assert.False(vm.IsBusy);
        context.Service.Verify(s => s.ExportToJsonAsync(path, It.IsAny<CancellationToken>()), Times.Once);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ImportReportsCommittedCountWithoutAnUnnecessarySeparatePreview()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ImportFilePath = context.ImportPath;
        context.Service.Setup(s => s.ImportFromJsonAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<int>.Success(3));

        await vm.ImportCommand.ExecuteAsync();

        Assert.Equal(CoreResources.MsgDataImported, vm.StatusMessage);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, CoreResources.MsgJsonRecordsImported, 3), vm.ResultSummary);
        Assert.False(vm.HasError);
        Assert.False(vm.IsBusy);
        context.Service.Verify(s => s.ImportFromJsonAsync(context.ImportPath, It.IsAny<CancellationToken>()), Times.Once);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PreviewDisplaysWarningsButDoesNotImport()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ImportFilePath = context.ImportPath;
        context.Service.Setup(s => s.ValidateImportAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<string>>.Success([CoreResources.WarningJsonImportIgnoredHistory]));
        await vm.ValidateImportCommand.ExecuteAsync();

        Assert.Equal(CoreResources.MsgJsonValidationSucceeded, vm.StatusMessage);
        Assert.Equal(CoreResources.WarningJsonImportIgnoredHistory, vm.WarningMessage);
        Assert.True(vm.HasWarning);
        Assert.False(vm.HasError);
        Assert.Empty(vm.ResultSummary);
        vm.ImportFilePath = Path.Combine(context.DirectoryPath, "another.json");
        Assert.Empty(vm.WarningMessage);
        Assert.False(vm.HasWarning);
        Assert.Empty(vm.StatusMessage);
        context.Service.Verify(s => s.ValidateImportAsync(context.ImportPath, It.IsAny<CancellationToken>()), Times.Once);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SuccessfulPreviewWithoutWarningsShowsCleanFeedback()
    {
        using var context = new TestContext();
        context.ViewModel.ImportFilePath = context.ImportPath;
        context.Service.Setup(s => s.ValidateImportAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<string>>.Success([]));
        await context.ViewModel.ValidateImportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.MsgJsonValidationSucceeded, context.ViewModel.StatusMessage);
        Assert.False(context.ViewModel.HasWarning);
        Assert.False(context.ViewModel.HasError);
    }

    [Theory]
    [InlineData("VALIDATION_FAILED")]
    [InlineData("SCHEMA_VALIDATION_FAILED")]
    public async Task CoreValidationDetailsArePreservedForPreviewAndImport(string code)
    {
        using var context = new TestContext();
        string detail = string.Format(CoreResources.ErrorJsonImportCategoryNotFound, 0, 9999);
        context.ViewModel.ImportFilePath = context.ImportPath;
        context.Service.Setup(s => s.ValidateImportAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<IReadOnlyList<string>>.Failure(detail, code));
        context.Service.Setup(s => s.ImportFromJsonAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<int>.Failure(detail, code));

        await context.ViewModel.ValidateImportCommand.ExecuteAsync();
        Assert.Equal(detail, context.ViewModel.ErrorMessage);
        Assert.True(context.ViewModel.HasError);
        await context.ViewModel.ImportCommand.ExecuteAsync();
        Assert.Equal(detail, context.ViewModel.ErrorMessage);
        Assert.Empty(context.ViewModel.ResultSummary);
        Assert.Empty(context.ViewModel.StatusMessage);
        Assert.False(context.ViewModel.IsBusy);
    }

    [Theory]
    [InlineData("ACCESS_DENIED")]
    [InlineData("EXPORT_IO_ERROR")]
    [InlineData("UNKNOWN")]
    public async Task ExportFailuresMapToSafeResources(string code)
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ExportFilePath = context.ExportPath;
        context.Service.Setup(s => s.ExportToJsonAsync(context.ExportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<int>.Failure("technical details", code));

        await vm.ExportCommand.ExecuteAsync();
        Assert.Equal(code == "ACCESS_DENIED" ? CoreResources.ErrorJsonTransferAccessDenied : CoreResources.ErrorJsonExportFailed, vm.ErrorMessage);
        Assert.True(vm.HasError);
        Assert.Empty(vm.ResultSummary);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task UnexpectedExceptionsRestoreCommandsAndDoNotLeakDetails()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ExportFilePath = context.ExportPath;
        vm.ImportFilePath = context.ImportPath;
        context.Service.Setup(s => s.ExportToJsonAsync(context.ExportPath, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("internal export details"));
        context.Service.Setup(s => s.ValidateImportAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("internal preview details"));
        context.Service.Setup(s => s.ImportFromJsonAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("internal import details"));

        await vm.ExportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.ErrorJsonExportFailed, vm.ErrorMessage);
        await vm.ValidateImportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.ErrorJsonImportReadFailed, vm.ErrorMessage);
        await vm.ImportCommand.ExecuteAsync();
        Assert.Equal(CoreResources.ErrorJsonImportPersistence, vm.ErrorMessage);
        Assert.False(vm.IsBusy);
        Assert.True(vm.ExportCommand.CanExecute(null));
        Assert.True(vm.ImportCommand.CanExecute(null));
        Assert.True(vm.ValidateImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task PendingExportBlocksAllCommandsAndFreezesPaths()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ExportFilePath = context.ExportPath;
        vm.ImportFilePath = context.ImportPath;
        var completion = new TaskCompletionSource<OperationResult<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Service.Setup(s => s.ExportToJsonAsync(context.ExportPath, It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        var properties = new List<string?>();
        vm.PropertyChanged += (_, e) => properties.Add(e.PropertyName);

        var pending = vm.ExportCommand.ExecuteAsync();
        try
        {
            Assert.True(vm.IsBusy);
            Assert.Equal(CoreResources.MsgJsonExportInProgress, vm.StatusMessage);
            Assert.False(vm.CanSelectFiles);
            Assert.False(vm.ExportCommand.CanExecute(null));
            Assert.False(vm.ValidateImportCommand.CanExecute(null));
            Assert.False(vm.ImportCommand.CanExecute(null));
            vm.ExportFilePath = "other.json";
            vm.ImportFilePath = "other.json";
            Assert.Equal(context.ExportPath, vm.ExportFilePath);
            Assert.Equal(context.ImportPath, vm.ImportFilePath);
            await vm.ExportAsync();
            await vm.ImportAsync();
            await vm.ValidateImportAsync();
            await vm.ExportCommand.ExecuteAsync();
            await vm.ImportCommand.ExecuteAsync();
            await vm.ValidateImportCommand.ExecuteAsync();
        }
        finally
        {
            completion.TrySetResult(OperationResult<int>.Success(1));
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.False(vm.IsBusy);
        Assert.Contains(nameof(vm.IsBusy), properties);
        Assert.Contains(nameof(vm.CanSelectFiles), properties);
        Assert.True(vm.ImportCommand.CanExecute(null));
        context.Service.Verify(s => s.ExportToJsonAsync(context.ExportPath, It.IsAny<CancellationToken>()), Times.Once);
        context.Service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SessionChangeClearsPathsAndDoesNotPublishOldImportResults()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ImportFilePath = context.ImportPath;
        vm.ExportFilePath = context.ExportPath;
        var completion = new TaskCompletionSource<OperationResult<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Service.Setup(s => s.ImportFromJsonAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        var pending = vm.ImportCommand.ExecuteAsync();
        try
        {
            Assert.True(vm.IsBusy);
            context.StartSession(UserRole.Cashier);
            vm.RefreshPermissions();
            Assert.False(vm.CanImportExport);
            Assert.Null(vm.ImportFilePath);
            Assert.Null(vm.ExportFilePath);
            Assert.Empty(vm.StatusMessage);
            context.StartSession(UserRole.Manager);
            vm.RefreshPermissions();
            Assert.True(vm.IsManager);
            Assert.False(vm.CanSelectFiles);
        }
        finally
        {
            completion.TrySetResult(OperationResult<int>.Success(5));
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.False(vm.IsBusy);
        Assert.Empty(vm.ResultSummary);
        Assert.Empty(vm.StatusMessage);
        Assert.Empty(vm.ErrorMessage);
        Assert.True(vm.CanSelectFiles);
        Assert.False(vm.ImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task NewInputClearsOldFailureAndNotifiesDerivedErrorState()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        var properties = new List<string?>();
        vm.PropertyChanged += (_, e) => properties.Add(e.PropertyName);
        vm.ImportFilePath = Path.Combine(context.DirectoryPath, "missing.json");
        await vm.ImportCommand.ExecuteAsync();
        Assert.True(vm.HasError);

        vm.ImportFilePath = context.ImportPath;
        Assert.False(vm.HasError);
        Assert.Contains(nameof(vm.ErrorMessage), properties);
        Assert.Contains(nameof(vm.HasError), properties);
        Assert.True(vm.ImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task RefreshNotificationFailureDoesNotMisreportCommittedImport()
    {
        using var context = new TestContext();
        var vm = context.ViewModel;
        vm.ImportFilePath = context.ImportPath;
        int notifications = 0;
        vm.DataImported += (_, _) =>
        {
            notifications++;
            throw new InvalidOperationException("refresh failure");
        };
        context.Service.Setup(s => s.ImportFromJsonAsync(context.ImportPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<int>.Success(1));

        await vm.ImportCommand.ExecuteAsync();

        Assert.Equal(1, notifications);
        Assert.Equal(CoreResources.MsgDataImported, vm.StatusMessage);
        Assert.False(vm.HasError);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task RealServicesImportAndExportJsonAndRevalidateModifiedFiles()
    {
        using var files = new TestContext();
        string databasePath = Path.Combine(files.DirectoryPath, "isolated.db");
        var factory = new CoffeeLoyaltyDbContextFactory(databasePath);

        try
        {
            new DatabaseInitializer(factory, new SeedDataFactory()).Initialize();
            int categoryId, managerId;
            using (var db = factory.CreateDbContext())
            {
                categoryId = db.Categories.Single(c => c.CategoryName == "Basic").Id;
                managerId = db.Employees.Single(e => e.EmployeeName == "manager").Id;
            }

            var session = new EmployeeSession();
            session.SetCurrentEmployee(new Employee("manager", UserRole.Manager) { Id = managerId });
            var drinks = new DrinkRepository(factory);
            var customers = new CustomerRepository(factory);
            var cards = new CardRepository(factory);
            var logs = new LogRepository(factory);
            var logService = new LogService(logs, session);
            var auth = new AuthService(new EmployeeRepository(factory), logService, session);
            var service = new DataTransferService(drinks, customers, cards, new PurchaseRepository(factory),
                logs, auth, logService, new EfTransactionFactory(factory), new CategoryRepository(factory));
            var vm = new ImportExportViewModel(service, auth);
            vm.ImportFilePath = files.ImportPath;
            vm.ExportFilePath = files.ExportPath;
            int explicitCardId = (await cards.GetAllAsync()).Select(c => c.Id).DefaultIfEmpty(0).Max() + 100;
            const int sourceCustomerId = 99999;
            var payload = new DataTransferPayloadDto
            {
                Customers = [new CustomerTransferDto { Id = sourceCustomerId, CategoryId = categoryId, CustomerName = "Transfer workflow test" }],
                Cards = [new CardTransferDto { Id = explicitCardId, CustomerId = sourceCustomerId, IsActive = true }],
                Logs = [new LogTransferDto { ActionType = "IgnoredTransferHistory" }]
            };

            await File.WriteAllTextAsync(files.ImportPath, JsonSerializer.Serialize(payload));
            int customersBefore = (await customers.GetAllAsync()).Count;
            await vm.ValidateImportCommand.ExecuteAsync();
            Assert.Equal(CoreResources.MsgJsonValidationSucceeded, vm.StatusMessage);
            Assert.Equal(CoreResources.WarningJsonImportIgnoredHistory, vm.WarningMessage);
            Assert.Equal(customersBefore, (await customers.GetAllAsync()).Count);

            // A successful preview is not permission to import a subsequently modified file.
            payload.Customers[0].BirthDate = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
            await File.WriteAllTextAsync(files.ImportPath, JsonSerializer.Serialize(payload));
            await vm.ImportCommand.ExecuteAsync();
            Assert.True(vm.HasError);
            Assert.Contains(string.Format(CoreResources.ErrorJsonImportBirthDateFuture, 0), vm.ErrorMessage);
            Assert.Equal(customersBefore, (await customers.GetAllAsync()).Count);
            Assert.Null(await cards.GetByIdAsync(explicitCardId));

            await File.WriteAllTextAsync(files.ImportPath, "{");
            await vm.ImportCommand.ExecuteAsync();
            Assert.Equal(CoreResources.ErrorJsonImportReadFailed, vm.ErrorMessage);
            Assert.Equal(customersBefore, (await customers.GetAllAsync()).Count);
            Assert.Null(await cards.GetByIdAsync(explicitCardId));

            payload.Customers[0].BirthDate = null;
            await File.WriteAllTextAsync(files.ImportPath, JsonSerializer.Serialize(payload));
            await vm.ImportCommand.ExecuteAsync();
            Assert.False(vm.HasError);
            Assert.Equal(CoreResources.MsgDataImported, vm.StatusMessage);
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, CoreResources.MsgJsonRecordsImported, 2), vm.ResultSummary);

            Customer imported = Assert.Single(await customers.GetAllAsync(), c => c.CustomerName == "Transfer workflow test");
            var card = await cards.GetByIdAsync(explicitCardId);
            Assert.NotNull(card);
            Assert.Equal(imported.Id, card.CustomerId);
            Assert.DoesNotContain(await logs.GetAllAsync(), l => l.ActionType == "IgnoredTransferHistory");

            await vm.ExportCommand.ExecuteAsync();
            Assert.False(vm.HasError);
            Assert.Equal(CoreResources.MsgDataExported, vm.StatusMessage);
            var exported = JsonSerializer.Deserialize<DataTransferPayloadDto>(await File.ReadAllTextAsync(files.ExportPath));
            Assert.NotNull(exported);
            Assert.Contains(exported.Customers, c => c.Id == imported.Id);
            Assert.Contains(exported.Cards, c => c.Id == explicitCardId && c.CustomerId == imported.Id);
            int exportedCount = exported.Customers.Count + exported.Cards.Count + exported.Drinks.Count +
                exported.Purchases.Count + exported.Logs.Count;
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, CoreResources.MsgJsonRecordsExported, exportedCount), vm.ResultSummary);
        }
        finally
        {
            // Release only this test database's pooled connection handles before the temp directory is deleted.
            if (File.Exists(databasePath))
            {
                using var db = factory.CreateDbContext();
                SqliteConnection.ClearPool((SqliteConnection)db.Database.GetDbConnection());
            }
        }
    }

    private sealed class TestContext : IDisposable
    {
        private Employee? _employee;
        public Mock<IDataTransferService> Service { get; } = new(MockBehavior.Strict);
        public Mock<IAuthService> Auth { get; } = new(MockBehavior.Strict);
        public ImportExportViewModel ViewModel { get; }
        public string DirectoryPath { get; }
        public string ExportPath { get; }
        public string ImportPath { get; }

        public TestContext(UserRole? role = UserRole.Manager)
        {
            DirectoryPath = Directory.CreateTempSubdirectory("CoffeeLoyalty-Issue121-").FullName;
            ExportPath = Path.Combine(DirectoryPath, "export.json");
            ImportPath = Path.Combine(DirectoryPath, "import.json");
            File.WriteAllText(ImportPath, "{}");
            StartSession(role);
            Auth.SetupGet(service => service.CurrentEmployee).Returns(() => _employee);
            Auth.SetupGet(service => service.IsAuthenticated).Returns(() => _employee is not null);
            Auth.Setup(service => service.HasPermission(UserRole.Manager))
                .Returns(() => _employee?.EmployeeRole == UserRole.Manager);
            ViewModel = new ImportExportViewModel(Service.Object, Auth.Object);
        }

        public void StartSession(UserRole? role)
        {
            _employee = role.HasValue
                ? new Employee("test_employee", role.Value, role == UserRole.Manager ? "test_password_not_used" : null, true) { Id = 42 }
                : null;
        }

        public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
    }
}
