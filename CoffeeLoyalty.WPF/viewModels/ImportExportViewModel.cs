using R = CoffeeLoyalty.Core.resources.CoreResources;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Commands;

namespace CoffeeLoyalty.WPF.ViewModels;

public sealed partial class ImportExportViewModel : ViewModelBase
{
    private readonly IDataTransferService _dataTransferService;
    private readonly IAuthService _authService;
    private Employee? _sessionEmployee;
    private long _sessionRevision;
    private string? _exportFilePath;
    private string? _importFilePath;
    private string _statusMessage = string.Empty;
    private string _resultSummary = string.Empty;
    private string _warningMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private bool _isBusy;

    public ImportExportViewModel(IDataTransferService dataTransferService, IAuthService authService,
        ICsvTransferService? csv = null, CoffeeLoyalty.WPF.Helpers.ICsvDialogs? dialogs = null)
    {
        _dataTransferService = dataTransferService ?? throw new ArgumentNullException(nameof(dataTransferService));
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _sessionEmployee = GetAuthorizedEmployee();

        _csv = csv;
        _dialogs = dialogs;
        ImportChoices = ExportChoices.ToArray();
        CsvExportCommand = new AsyncRelayCommand(_ => RunCsvAsync(TransferOperation.Export), _ => Ready && ExportChoice != null);
        CsvBrowseCommand = new RelayCommand(_ => BrowseCsv(), _ => CanBrowseCsv);
        CsvValidateCommand = new AsyncRelayCommand(_ => RunCsvAsync(TransferOperation.ValidateImport), _ => CanBrowseCsv && CanImport);
        CsvImportCommand = new AsyncRelayCommand(_ => RunCsvAsync(TransferOperation.Import), _ => CanBrowseCsv && CanImport && _preview is { Changes: > 0 });

        ExportCommand = new AsyncRelayCommand(_ => ExportAsync(), _ => CanExport);
        ValidateImportCommand = new AsyncRelayCommand(_ => ValidateImportAsync(), _ => CanImport);
        ImportCommand = new AsyncRelayCommand(_ => ImportAsync(), _ => CanImport);
    }

    // Notify the shell only when an import has actually committed records.
    public event EventHandler? DataImported;

    public AsyncRelayCommand ExportCommand { get; }
    public AsyncRelayCommand ValidateImportCommand { get; }
    public AsyncRelayCommand ImportCommand { get; }

    public string? ExportFilePath
    {
        get => _exportFilePath;
        set => SetFilePath(ref _exportFilePath, value, nameof(ExportFilePath));
    }

    public string? ImportFilePath
    {
        get => _importFilePath;
        set => SetFilePath(ref _importFilePath, value, nameof(ImportFilePath));
    }

    public bool IsManager => GetAuthorizedEmployee() is not null;
    public bool CanImportExport => IsManager;
    public bool CanSelectFiles => CanImportExport && !IsBusy;
    public bool CanExport => CanSelectFiles && !string.IsNullOrWhiteSpace(ExportFilePath);
    public bool CanImport => CanSelectFiles && !string.IsNullOrWhiteSpace(ImportFilePath);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                RaiseCommandAvailability();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string ResultSummary
    {
        get => _resultSummary;
        private set => SetProperty(ref _resultSummary, value);
    }

    public string WarningMessage
    {
        get => _warningMessage;
        private set
        {
            if (SetProperty(ref _warningMessage, value))
                OnPropertyChanged(nameof(HasWarning));
        }
    }

    public bool HasWarning => !string.IsNullOrEmpty(WarningMessage);

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    // The host refreshes permissions when sessions change. Old file paths and results are private to the session.
    public void RefreshPermissions()
    {
        SynchronizeSession();
        OnPropertyChanged(nameof(IsManager));
        OnPropertyChanged(nameof(CanImportExport));
        RaiseCommandAvailability();
    }

    public Task ExportAsync() => RunAsync(TransferOperation.Export);
    public Task ValidateImportAsync() => RunAsync(TransferOperation.ValidateImport);
    public Task ImportAsync() => RunAsync(TransferOperation.Import);

    // Keep progress, session checks, validation and error handling identical for all transfer operations.
    private async Task RunAsync(TransferOperation operation)
    {
        RefreshPermissions();
        if (IsBusy)
            return;

        if (!CanImportExport)
        {
            ClearFeedback();
            ErrorMessage = CoreResources.ErrorJsonTransferAccessDenied;
            return;
        }

        Employee? employee = _sessionEmployee;
        long revision = _sessionRevision;
        bool exporting = operation == TransferOperation.Export;
        string? selectedPath = exporting ? ExportFilePath : ImportFilePath;

        IsBusy = true;
        try
        {
            ClearFeedback();
            var pathResult = ValidateFilePath(selectedPath, exporting);
            if (!pathResult.IsSuccess)
            {
                ErrorMessage = pathResult.ErrorMessage!;
                return;
            }

            string path = pathResult.Value!;
            StatusMessage = operation switch
            {
                TransferOperation.Export => CoreResources.MsgJsonExportInProgress,
                TransferOperation.ValidateImport => CoreResources.MsgJsonValidationInProgress,
                _ => CoreResources.MsgJsonImportInProgress
            };

            if (operation == TransferOperation.ValidateImport)
            {
                var validation = await _dataTransferService.ValidateImportAsync(path);
                if (!CanPublish(employee, revision))
                    return;

                if (!validation.IsSuccess || validation.Value is null)
                {
                    ShowFailure(validation, operation);
                    return;
                }

                StatusMessage = CoreResources.MsgJsonValidationSucceeded;
                WarningMessage = string.Join(Environment.NewLine, validation.Value);
                return;
            }

            // Preview is optional. Core validates the exact payload again inside ImportFromJsonAsync.
            // No JSON parsing, database writes or transaction handling belong in this ViewModel.
            var result = exporting
                ? await _dataTransferService.ExportToJsonAsync(path)
                : await _dataTransferService.ImportFromJsonAsync(path);

            if (!CanPublish(employee, revision))
                return;

            if (!result.IsSuccess)
            {
                ShowFailure(result, operation);
                return;
            }

            StatusMessage = exporting ? CoreResources.MsgDataExported : CoreResources.MsgDataImported;
            ResultSummary = string.Format(CultureInfo.CurrentCulture,
                exporting ? CoreResources.MsgJsonRecordsExported : CoreResources.MsgJsonRecordsImported,
                result.Value);

            if (!exporting && result.Value > 0)
                NotifyDataImported();
        }
        catch (Exception)
        {
            // Unexpected exceptions must never expose file contents, stack traces or technical details.
            if (CanPublish(employee, revision))
            {
                ClearFeedback();
                ErrorMessage = DefaultError(operation);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void NotifyDataImported()
    {
        try
        {
            DataImported?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            // Presentation refresh must not turn a committed import into a reported failure.
            Trace.TraceWarning("Import refresh notification failed: {0}", exception.GetType().Name);
        }
    }

    private void ShowFailure(OperationResult result, TransferOperation operation)
    {
        ClearFeedback();

        // Core constructs English validation messages from resources, including specific record errors.
        // Only known validation codes may pass through that detail; unexpected failures use safe resources.
        ErrorMessage = result.ErrorCode switch
        {
            "ACCESS_DENIED" => CoreResources.ErrorJsonTransferAccessDenied,
            "INVALID_FILE_PATH" => operation == TransferOperation.Export
                ? CoreResources.ErrorJsonExportInvalidPath : CoreResources.ErrorJsonImportInvalidPath,
            "INVALID_FILE_EXTENSION" => CoreResources.ErrorJsonFileExtension,
            "FILE_NOT_FOUND" => CoreResources.ErrorJsonFileNotFound,
            "INVALID_JSON" => CoreResources.ErrorJsonImportEmpty,
            "INVALID_PAYLOAD" => CoreResources.ErrorJsonImportInvalidPayload,
            "SCHEMA_VALIDATION_FAILED" or "VALIDATION_FAILED" => result.ErrorMessage ?? DefaultError(operation),
            "REPOSITORY_READ_FAILED" or "EXPORT_REPOSITORY_ERROR" => CoreResources.ErrorDatabaseConnection,
            "IMPORT_READ_ERROR" => CoreResources.ErrorJsonImportReadFailed,
            "IMPORT_PERSISTENCE_ERROR" => CoreResources.ErrorJsonImportPersistence,
            "EXPORT_IO_ERROR" => CoreResources.ErrorJsonExportFailed,
            _ => DefaultError(operation)
        };
    }

    private static string DefaultError(TransferOperation operation) => operation switch
    {
        TransferOperation.Export => CoreResources.ErrorJsonExportFailed,
        TransferOperation.ValidateImport => CoreResources.ErrorJsonImportReadFailed,
        _ => CoreResources.ErrorJsonImportPersistence
    };

    // The file picker selects a destination, not a database operation. Validate only file-system prerequisites here.
    private static OperationResult<string> ValidateFilePath(string? selectedPath, bool exporting)
    {
        if (string.IsNullOrWhiteSpace(selectedPath))
            return OperationResult<string>.Failure(CoreResources.ErrorJsonPathEmpty);

        string invalidPath = exporting ? CoreResources.ErrorJsonExportInvalidPath : CoreResources.ErrorJsonImportInvalidPath;

        try
        {
            string path = selectedPath.Trim();
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                return OperationResult<string>.Failure(CoreResources.ErrorJsonPathInvalidCharacters);

            string fullPath = Path.GetFullPath(path);
            string fileName = Path.GetFileName(fullPath);
            if (string.IsNullOrEmpty(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                IsReservedDeviceName(fileName))
                return OperationResult<string>.Failure(CoreResources.ErrorJsonPathInvalidCharacters);

            if (!string.Equals(Path.GetExtension(fullPath), ".json", StringComparison.OrdinalIgnoreCase))
                return OperationResult<string>.Failure(CoreResources.ErrorJsonFileExtension);

            if (exporting)
            {
                if (Directory.Exists(fullPath))
                    return OperationResult<string>.Failure(invalidPath);

                // SaveFileDialog chooses an existing folder. Do not create folders while validating input.
                if (!Directory.Exists(Path.GetDirectoryName(fullPath)))
                    return OperationResult<string>.Failure(CoreResources.ErrorJsonExportDirectoryNotFound);
            }
            else if (!File.Exists(fullPath))
            {
                return OperationResult<string>.Failure(CoreResources.ErrorJsonFileNotFound);
            }

            return OperationResult<string>.Success(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return OperationResult<string>.Failure(invalidPath);
        }
    }

    // Windows reserves device names even when a file extension is supplied.
    private static bool IsReservedDeviceName(string fileName)
    {
        string name = fileName.Split('.')[0].TrimEnd().ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" ||
            (name.Length == 4 &&
             (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal)) &&
             "123456789¹²³".Contains(name[3]));
    }

    private void SetFilePath(ref string? field, string? value, string propertyName)
    {
        RefreshPermissions();
        if (!CanSelectFiles)
            return;

        if (SetProperty(ref field, value, propertyName))
        {
            ClearFeedback();
            RaiseCommandAvailability();
        }
    }

    private Employee? GetAuthorizedEmployee()
    {
        var employee = _authService.CurrentEmployee;
        return employee is { Id: > 0, EmployeeRole: UserRole.Manager } &&
            _authService.IsAuthenticated && _authService.HasPermission(UserRole.Manager)
            ? employee : null;
    }

    private void SynchronizeSession()
    {
        var employee = GetAuthorizedEmployee();
        if (!ReferenceEquals(employee, _sessionEmployee))
        {
            _sessionEmployee = employee;
            _sessionRevision++;
            ExportNotice = new(R.CsvExportHelp, R.CsvSaveHelp);
            ImportNotice = new(R.CsvImportHelp, R.CsvReviewHelp);
            SetProperty(ref _exportChoice, null, nameof(ExportChoice));
            SetProperty(ref _importChoice, null, nameof(ImportChoice));
            SetProperty(ref _exportFilePath, null, nameof(ExportFilePath));
            SetProperty(ref _importFilePath, null, nameof(ImportFilePath));
            ClearFeedback();
        }
    }

    private bool CanPublish(Employee? employee, long revision)
    {
        RefreshPermissions();
        return employee is not null && revision == _sessionRevision &&
            ReferenceEquals(employee, _sessionEmployee);
    }

    private void ClearFeedback()
    {
        _preview = null;
        StatusMessage = string.Empty;
        ResultSummary = string.Empty;
        WarningMessage = string.Empty;
        ErrorMessage = string.Empty;
    }

    private void RaiseCommandAvailability()
    {
        OnPropertyChanged(nameof(CanSelectFiles));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanImport));
        CsvExportCommand.RaiseCanExecuteChanged();
        CsvBrowseCommand.RaiseCanExecuteChanged();
        CsvValidateCommand.RaiseCanExecuteChanged();
        CsvImportCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
        ValidateImportCommand.RaiseCanExecuteChanged();
        ImportCommand.RaiseCanExecuteChanged();
    }

    private enum TransferOperation
    {
        Export,
        ValidateImport,
        Import
    }
}
