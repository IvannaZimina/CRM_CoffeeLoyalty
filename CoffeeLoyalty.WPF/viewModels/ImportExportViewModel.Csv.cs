using System.IO;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.WPF.Commands;
using CoffeeLoyalty.WPF.Helpers;
using R = CoffeeLoyalty.Core.resources.CoreResources;

namespace CoffeeLoyalty.WPF.ViewModels;

public sealed record CsvChoice(CsvCategory Category, string Label)
{
    public override string ToString() => Label;
}

public sealed record CsvNotice(string Title, string Detail, bool IsError = false);

public sealed partial class ImportExportViewModel
{
    private readonly ICsvTransferService? _csv;
    private readonly ICsvDialogs? _dialogs;
    private CsvChoice? _exportChoice;
    private CsvChoice? _importChoice;
    private CsvPreview? _preview;

    private CsvNotice _exportNotice = new(R.CsvExportHelp, R.CsvSaveHelp);
    private CsvNotice _importNotice = new(R.CsvImportHelp, R.CsvReviewHelp);

    public CsvNotice ExportNotice
    {
        get => _exportNotice;
        private set => SetProperty(ref _exportNotice, value);
    }

    public CsvNotice ImportNotice
    {
        get => _importNotice;
        private set => SetProperty(ref _importNotice, value);
    }

    public string ExportTip => ExportChoice?.Category switch
    {
        CsvCategory.Purchases => R.CsvReceiptHelp,
        CsvCategory.AuditLogs => R.CsvLogHelp,
        _ => R.CsvExcelHint
    };

    private string ImportTip => ImportChoice?.Category switch
    {
        CsvCategory.Purchases => R.CsvReceiptHelp,
        CsvCategory.AuditLogs => R.CsvLogHelp,
        CsvCategory.Customers => R.CsvCustomerHelp,
        CsvCategory.Drinks => R.CsvDrinkHelp,
        CsvCategory.LoyaltyCards => R.CsvCardHelp,
        _ => R.CsvReviewHelp
    };

    public IReadOnlyList<CsvChoice> ExportChoices { get; } =
    [
        new(CsvCategory.Drinks, R.LblAuditGroupDrinks),
        new(CsvCategory.Customers, R.LblAuditGroupCustomers),
        new(CsvCategory.LoyaltyCards, R.LblAuditGroupLoyaltyCards),
        new(CsvCategory.Purchases, R.LblAuditGroupPurchases),
        new(CsvCategory.AuditLogs, R.TitleAuditLogs)
    ];

    public IReadOnlyList<CsvChoice> ImportChoices { get; }
    public CsvChoice? ExportChoice
    {
        get => _exportChoice;
        set
        {
            if (!CanSelectFiles || !SetProperty(ref _exportChoice, value)) return;
            OnPropertyChanged(nameof(ExportTip));
            ExportNotice = new(R.CsvExportHelp, R.CsvSaveHelp);
            RaiseCommandAvailability();
        }
    }

    public CsvChoice? ImportChoice
    {
        get => _importChoice;
        set
        {
            if (!CanSelectFiles || !SetProperty(ref _importChoice, value)) return;
            ImportFilePath = null;
            ImportNotice = new(R.CsvImportHelp, ImportTip);
            ClearFeedback();
            RaiseCommandAvailability();
        }
    }

    public AsyncRelayCommand CsvExportCommand { get; }
    public RelayCommand CsvBrowseCommand { get; }
    public AsyncRelayCommand CsvValidateCommand { get; }
    public AsyncRelayCommand CsvImportCommand { get; }
    private bool Ready => CanSelectFiles && _csv != null && _dialogs != null;
    private bool CanBrowseCsv => Ready && ImportChoice != null && ImportChoices.Contains(ImportChoice);

    private void BrowseCsv()
    {
        RefreshPermissions();
        if (!CanBrowseCsv) return;
        var employee = _sessionEmployee;
        var revision = _sessionRevision;
        try
        {
            if (_dialogs!.Open() is string path && CanPublish(employee, revision))
            {
                ClearFeedback();
                ImportFilePath = path;
                ImportNotice = new(R.CsvValidate, ImportTip);
                RaiseCommandAvailability();
            }
        }
        catch (Exception)
        {
            if (!CanPublish(employee, revision)) return;
            ClearFeedback();
            ImportNotice = new(R.CsvImportProblem, R.CsvFileError, true);
            RaiseCommandAvailability();
        }
    }

    private async Task RunCsvAsync(TransferOperation operation)
    {
        RefreshPermissions();
        if (!Ready) return;
        var employee = _sessionEmployee;
        var revision = _sessionRevision;
        var preview = _preview;
        var choice = operation == TransferOperation.Export ? ExportChoice : ImportChoice;
        if (choice == null) return;
        IsBusy = true;
        try
        {
            if (operation == TransferOperation.Export)
            {
                var destination = _dialogs!.Save(choice.Category);
                if (destination == null || !CanPublish(employee, revision)) return;
                if (ImportFilePath != null && string.Equals(Path.GetFullPath(ImportFilePath),
                    Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
                {
                    ClearFeedback();
                    ImportNotice = new(R.CsvValidate, ImportTip);
                }
                ExportNotice = new(R.CsvWorking, choice.Label);
                int count = await _csv!.ExportAsync(choice.Category, destination);
                if (!CanPublish(employee, revision)) return;
                ExportNotice = new(string.Format(R.CsvExported, count), destination);
                return;
            }

            var path = ImportFilePath!;
            if (operation == TransferOperation.ValidateImport)
            {
                ClearFeedback();
                StatusMessage = R.CsvWorking;
                ImportNotice = new(R.CsvWorking, choice.Label);
                var result = await _csv!.PreviewAsync(choice.Category, path);
                if (!CanPublish(employee, revision)) return;
                _preview = result;
                StatusMessage = result.Changes == 0 ? R.CsvNoChanges : R.CsvReady;
                ResultSummary = choice.Category switch
                {
                    CsvCategory.Purchases => string.Format(R.CsvReceiptSummary, result.Added, result.Unchanged),
                    CsvCategory.AuditLogs => string.Format(R.CsvLogSummary, result.Added, result.Unchanged),
                    _ => string.Format(R.CsvSummary, choice.Label, result.Added, result.Updated, result.Unchanged)
                };
                ImportNotice = new(StatusMessage, ResultSummary);
                return;
            }

            if (preview == null || preview.Category != choice.Category || preview.Changes == 0) return;
            if (!_dialogs!.Confirm(Path.GetFileName(path) + Environment.NewLine + ResultSummary) ||
                !CanPublish(employee, revision)) return;
            _preview = null;
            StatusMessage = R.CsvWorking;
            ImportNotice = new(R.CsvWorking, ResultSummary);
            await _csv!.ImportAsync(preview, path);
            if (!CanPublish(employee, revision)) return;
            StatusMessage = R.MsgDataImported;
            ImportNotice = new(StatusMessage, ResultSummary);
            NotifyDataImported();
        }
        catch (Exception ex)
        {
            if (!CanPublish(employee, revision)) return;
            string message = ex is CsvValidationException validation ? validation.Message :
                ex is IOException or UnauthorizedAccessException ? R.CsvFileError : R.CsvFailure;
            if (operation == TransferOperation.Export)
                ExportNotice = new(R.CsvExportProblem, message, true);
            else
            {
                ClearFeedback();
                ErrorMessage = message;
                ImportNotice = new(R.CsvImportProblem, message, true);
            }
        }
        finally { IsBusy = false; }
    }
}
