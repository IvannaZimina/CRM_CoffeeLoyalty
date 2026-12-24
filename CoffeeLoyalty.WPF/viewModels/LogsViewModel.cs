using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Commands;

namespace CoffeeLoyalty.WPF.ViewModels;

public sealed record LogActionFilterOption(string ActionType, string DisplayName);

public sealed class LogsViewModel : ViewModelBase
{
    private readonly ILogService _logService;
    private readonly IAuthService _authService;
    private readonly ObservableCollection<LogActionFilterOption> _logTypes = new();
    private Employee? _sessionEmployee;
    private long _sessionRevision;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private string _selectedLogType = string.Empty;
    private string _statusMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private bool _isBusy;

    public LogsViewModel(ILogService logService, IAuthService authService)
    {
        _logService = logService ?? throw new ArgumentNullException(nameof(logService));
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        AvailableLogTypes = new ReadOnlyObservableCollection<LogActionFilterOption>(_logTypes);
        ResetLogTypes();
        _sessionEmployee = GetAuthorizedEmployee();

        LoadLogsCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => CanLoadLogs);
        ApplyFilterCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => CanLoadLogs);
        ClearFiltersCommand = new AsyncRelayCommand(_ => ClearFiltersAsync(), _ => CanLoadLogs);
    }

    public ObservableCollection<LogEntry> Logs { get; } = new();
    public ReadOnlyObservableCollection<LogActionFilterOption> AvailableLogTypes { get; }
    public AsyncRelayCommand LoadLogsCommand { get; }
    public AsyncRelayCommand ApplyFilterCommand { get; }
    public AsyncRelayCommand ClearFiltersCommand { get; }

    public DateTime? FromDate
    {
        get => _fromDate;
        set => SetProperty(ref _fromDate, value?.Date);
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set => SetProperty(ref _toDate, value?.Date);
    }

    // Empty string represents all actions; other values are the original stored action names.
    public string SelectedLogType
    {
        get => _selectedLogType;
        set => SetProperty(ref _selectedLogType, value?.Trim() ?? string.Empty);
    }

    public bool IsManager => GetAuthorizedEmployee() is not null;
    public bool CanViewLogs => IsManager;
    public bool CanLoadLogs => CanViewLogs && !IsBusy;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseCommandAvailability();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    // The host calls this on session changes; old in-flight results must never reach a new session.
    public void RefreshPermissions()
    {
        var employee = GetAuthorizedEmployee();
        if (employee is null || !ReferenceEquals(employee, _sessionEmployee))
        {
            _sessionEmployee = employee;
            _sessionRevision++;
            Logs.Clear();
            ResetFilters();
            ResetLogTypes();
            StatusMessage = string.Empty;
            ErrorMessage = string.Empty;
        }

        OnPropertyChanged(nameof(IsManager));
        OnPropertyChanged(nameof(CanViewLogs));
        RaiseCommandAvailability();
    }

    public async Task LoadAsync()
    {
        RefreshPermissions();
        if (!CanLoadLogs)
        {
            return;
        }

        var employee = _sessionEmployee;
        var revision = _sessionRevision;
        var from = FromDate;
        var to = ToDate;
        var action = SelectedLogType;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;

        if (from.HasValue && to.HasValue && from.Value > to.Value)
        {
            Logs.Clear();
            ErrorMessage = CoreResources.ValLogDateRangeInvalid;
            return;
        }

        IsBusy = true;
        try
        {
            var result = await QueryAsync(from, to, action);
            if (!IsCurrentSession(employee, revision))
            {
                RefreshPermissions();
                return;
            }

            // Do not publish results for filters edited while the query was running.
            if (FromDate != from || ToDate != to || SelectedLogType != action)
            {
                Logs.Clear();
                return;
            }

            if (!result.IsSuccess || result.Value is null)
            {
                Logs.Clear();
                ErrorMessage = result.ErrorCode switch
                {
                    "ACCESS_DENIED" => CoreResources.LogServiceAccessDenied,
                    "INVALID_FILTER" => CoreResources.LogServiceInvalidFilter,
                    _ => CoreResources.LogServiceReadFailed
                };
                return;
            }

            // Preserve legacy/custom action names as well as the current enum values.
            AddLogTypes(result.Value.Select(entry => entry.ActionType));
            var matches = result.Value.Where(entry => Matches(entry, from, to, action)).ToArray();
            Logs.Clear();
            foreach (var entry in matches)
            {
                Logs.Add(entry);
            }

            StatusMessage = Logs.Count == 0
                ? CoreResources.MsgNoResults
                : string.Format(CultureInfo.CurrentCulture, CoreResources.MsgAuditEntriesLoaded, Logs.Count);
        }
        catch (Exception)
        {
            if (IsCurrentSession(employee, revision))
            {
                Logs.Clear();
                ErrorMessage = CoreResources.LogServiceReadFailed;
            }
            else
            {
                RefreshPermissions();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearFiltersAsync()
    {
        RefreshPermissions();
        if (!CanLoadLogs)
        {
            return;
        }

        ResetFilters();
        await LoadAsync();
    }

    private Task<OperationResult<IReadOnlyList<LogEntry>>> QueryAsync(
        DateTime? from, DateTime? to, string action)
    {
        // A calendar day is local time, but the persisted audit timestamps are UTC.
        // Query through the next local midnight; the final comparison excludes that midnight.
        if (from.HasValue && to.HasValue &&
            from.Value > DateTime.MinValue.Date.AddDays(1) &&
            to.Value < DateTime.MaxValue.Date)
        {
            var start = DateTime.SpecifyKind(from.Value, DateTimeKind.Local).ToUniversalTime();
            var end = DateTime.SpecifyKind(to.Value.AddDays(1), DateTimeKind.Local).ToUniversalTime();
            return _logService.GetByDateRangeAsync(start, end);
        }

        // The Core API accepts two date bounds, not open-ended queries.
        return string.IsNullOrEmpty(action)
            ? _logService.GetAllAsync()
            : _logService.GetByActionTypeAsync(action);
    }

    private static bool Matches(LogEntry entry, DateTime? from, DateTime? to, string action)
    {
        if (!string.IsNullOrEmpty(action) &&
            !string.Equals(entry.ActionType, action, StringComparison.Ordinal))
        {
            return false;
        }

        var timestamp = entry.TimeStamp.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(entry.TimeStamp, DateTimeKind.Utc)
            : entry.TimeStamp;
        var localDate = timestamp.ToLocalTime().Date;
        return (!from.HasValue || localDate >= from.Value) &&
               (!to.HasValue || localDate <= to.Value);
    }

    private Employee? GetAuthorizedEmployee()
    {
        var employee = _authService.CurrentEmployee;
        return employee is { Id: > 0 } && _authService.IsAuthenticated &&
               _authService.HasPermission(UserRole.Manager)
            ? employee
            : null;
    }

    private bool IsCurrentSession(Employee? employee, long revision) =>
        employee is not null && revision == _sessionRevision &&
        ReferenceEquals(employee, GetAuthorizedEmployee());

    private void ResetFilters()
    {
        FromDate = null;
        ToDate = null;
        SelectedLogType = string.Empty;
    }

    private void ResetLogTypes()
    {
        _logTypes.Clear();
        _logTypes.Add(new LogActionFilterOption(string.Empty, CoreResources.LblAllLogActions));
        AddLogTypes(Enum.GetNames<LogActionType>());
    }

    private void AddLogTypes(IEnumerable<string> actions)
    {
        var known = new HashSet<string>(_logTypes.Select(option => option.ActionType), StringComparer.Ordinal);
        foreach (var action in actions.Where(value => !string.IsNullOrWhiteSpace(value))
                     .Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal))
        {
            if (known.Add(action))
            {
                // Stored action names stay unchanged for exact filtering.
                var label = action.StartsWith("Log", StringComparison.Ordinal) &&
                            action.Length > 3 && char.IsUpper(action[3])
                    ? action.Substring(3)
                    : action;
                label = Regex.Replace(label, @"(?<=[a-z0-9])(?=[A-Z])", " ");
                _logTypes.Add(new LogActionFilterOption(action, label));
            }
        }
    }

    private void RaiseCommandAvailability()
    {
        OnPropertyChanged(nameof(CanLoadLogs));
        LoadLogsCommand.RaiseCanExecuteChanged();
        ApplyFilterCommand.RaiseCanExecuteChanged();
        ClearFiltersCommand.RaiseCanExecuteChanged();
    }
}
