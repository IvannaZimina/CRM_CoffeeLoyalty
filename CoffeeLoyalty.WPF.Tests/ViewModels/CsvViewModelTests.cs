using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;
using Moq;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class CsvViewModelTests
{
    private readonly Mock<ICsvTransferService> _service = new(MockBehavior.Strict);
    private readonly Mock<ICsvDialogs> _dialogs = new(MockBehavior.Strict);
    private readonly Mock<IAuthService> _auth = new();
    private readonly ImportExportViewModel _vm;

    public CsvViewModelTests()
    {
        _auth.SetupGet(a => a.CurrentEmployee).Returns(new Employee("manager", UserRole.Manager) { Id = 1 });
        _auth.SetupGet(a => a.IsAuthenticated).Returns(true);
        _auth.Setup(a => a.HasPermission(UserRole.Manager)).Returns(true);
        _vm = new ImportExportViewModel(Mock.Of<IDataTransferService>(), _auth.Object, _service.Object, _dialogs.Object);
    }

    [Fact]
    public async Task ExportAsksForDestinationOnlyAfterSelectionAndCancellationDoesNothing()
    {
        Assert.False(_vm.CsvExportCommand.CanExecute(null));
        _vm.ExportChoice = _vm.ExportChoices.Single(c => c.Category == CsvCategory.Purchases);
        Assert.True(_vm.CsvExportCommand.CanExecute(null));
        _dialogs.Setup(d => d.Save(CsvCategory.Purchases)).Returns((string?)null);
        await _vm.CsvExportCommand.ExecuteAsync();
        Assert.False(_vm.HasError);
        _service.VerifyNoOtherCalls();
        _dialogs.Setup(d => d.Save(CsvCategory.Purchases)).Returns("orders.csv");
        _service.Setup(s => s.ExportAsync(CsvCategory.Purchases, "orders.csv", It.IsAny<CancellationToken>())).ReturnsAsync(2);
        await _vm.CsvExportCommand.ExecuteAsync();
        Assert.Equal("orders.csv", _vm.ExportNotice.Detail);
        Assert.False(_vm.IsBusy);
    }

    [Fact]
    public async Task OnlyConfirmedChangesRefreshTheShell()
    {
        int refreshes = 0;
        _vm.DataImported += (_, _) => refreshes++;
        _vm.ImportChoice = _vm.ImportChoices.Single(c => c.Category == CsvCategory.Drinks);
        _dialogs.Setup(d => d.Open()).Returns("menu.csv");
        _vm.CsvBrowseCommand.Execute(null);
        Assert.False(_vm.CsvImportCommand.CanExecute(null));
        var preview = new CsvPreview(CsvCategory.Drinks, "version", 1, 2, 0);
        _service.Setup(s => s.PreviewAsync(CsvCategory.Drinks, "menu.csv", It.IsAny<CancellationToken>())).ReturnsAsync(preview);
        await _vm.CsvValidateCommand.ExecuteAsync();
        Assert.True(_vm.CsvImportCommand.CanExecute(null));
        Assert.Contains("Updates: 2", _vm.ResultSummary);
        _dialogs.SetupSequence(d => d.Confirm(It.IsAny<string>())).Returns(false).Returns(true);
        _service.Setup(s => s.ImportAsync(preview, "menu.csv", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        await _vm.CsvImportCommand.ExecuteAsync();
        Assert.Equal(0, refreshes);
        await _vm.CsvImportCommand.ExecuteAsync();
        Assert.Equal(1, refreshes);
        Assert.False(_vm.CsvImportCommand.CanExecute(null));
        _service.Verify(s => s.ImportAsync(preview, "menu.csv", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(CsvCategory.Purchases)]
    [InlineData(CsvCategory.AuditLogs)]
    public async Task HistoryPreviewAndExportFeedbackAreIndependent(CsvCategory category)
    {
        Assert.Equal(5, _vm.ImportChoices.Count);
        _vm.ImportChoice = _vm.ImportChoices.Single(c => c.Category == category);
        _vm.ImportFilePath = "input.csv";
        var preview = new CsvPreview(category, "abc", 1, 0, 3);
        _service.Setup(s => s.PreviewAsync(category, "input.csv", It.IsAny<CancellationToken>())).ReturnsAsync(preview);
        await _vm.CsvValidateCommand.ExecuteAsync();
        var summary = _vm.ImportNotice;
        Assert.Contains("Skipped: 3", summary.Detail);
        _vm.ExportChoice = _vm.ExportChoices[0];
        _dialogs.Setup(d => d.Save(CsvCategory.Drinks)).Returns("menu.csv");
        _service.Setup(s => s.ExportAsync(CsvCategory.Drinks, "menu.csv", It.IsAny<CancellationToken>())).ReturnsAsync(2);
        await _vm.CsvExportCommand.ExecuteAsync();
        Assert.Equal("menu.csv", _vm.ExportNotice.Detail);
        Assert.Equal(summary, _vm.ImportNotice);
        Assert.True(_vm.CsvImportCommand.CanExecute(null));
        _auth.SetupGet(a => a.IsAuthenticated).Returns(false);
        _vm.RefreshPermissions();
        Assert.DoesNotContain("menu.csv", _vm.ExportNotice.Detail);
        Assert.NotEqual(summary, _vm.ImportNotice);
    }

    [Fact]
    public void CategoryChangeAndLogoutDiscardPrivateSelections()
    {
        _vm.ImportChoice = _vm.ImportChoices[0];
        _vm.ImportFilePath = "private.csv";
        _vm.ImportChoice = _vm.ImportChoices[1];
        Assert.Null(_vm.ImportFilePath);
        _vm.ImportFilePath = "private.csv";
        _auth.SetupGet(a => a.IsAuthenticated).Returns(false);
        _vm.RefreshPermissions();
        Assert.Null(_vm.ImportChoice);
        Assert.Null(_vm.ImportFilePath);
        Assert.False(_vm.CsvBrowseCommand.CanExecute(null));
        Assert.False(_vm.CsvValidateCommand.CanExecute(null));
    }
}
