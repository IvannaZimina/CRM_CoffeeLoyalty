using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.interfaces.services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Commands;
using CoffeeLoyalty.WPF.Helpers;

namespace CoffeeLoyalty.WPF.ViewModels;

// Category is set only for a whole-category filter; action keys are never synthesized.
public sealed record LogActionFilterOption(
    string ActionType, AuditActionDisplay Presentation, AuditActionCategory? Category = null)
{
    public string DisplayName => Presentation.DisplayName;
}

public sealed record LogActionFilterGroup(
    AuditCategoryDisplay Display,
    LogActionFilterOption AllActions,
    IReadOnlyList<LogActionFilterOption> Actions,
    IReadOnlyList<LogActionFilterOption> Errors)
{
    public bool HasErrors => Errors.Count > 0;
}

public sealed class LogsViewModel : ViewModelBase
{
    private readonly ILogService _logService;
    private readonly IAuthService _authService;
    private readonly ObservableCollection<LogActionFilterOption> _logTypes = new();
    private Employee? _sessionEmployee;
    private long _sessionRevision;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private LogActionFilterOption _selectedFilter;
    private IReadOnlyList<LogActionFilterGroup> _logActionGroups = Array.Empty<LogActionFilterGroup>();
    private long _filterRevision;
    private string _statusMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private bool _isBusy;

    public LogsViewModel(ILogService logService, IAuthService authService)
    {
        _logService = logService ?? throw new ArgumentNullException(nameof(logService));
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        AvailableLogTypes = new ReadOnlyObservableCollection<LogActionFilterOption>(_logTypes);
        _selectedFilter = AllActionsOption;
        ResetLogTypes();
        _sessionEmployee = GetAuthorizedEmployee();

        LoadLogsCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => CanLoadLogs);
        ApplyFilterCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => CanLoadLogs);
        ClearFiltersCommand = new AsyncRelayCommand(_ => ClearFiltersAsync(), _ => CanLoadLogs);
    }

    public ObservableCollection<LogEntry> Logs { get; } = new();
    public ReadOnlyObservableCollection<LogActionFilterOption> AvailableLogTypes { get; }
    public LogActionFilterOption AllActionsOption { get; } =
        new(string.Empty, AuditLogPresentation.ForAction(string.Empty));

    public IReadOnlyList<LogActionFilterGroup> LogActionGroups
    {
        get => _logActionGroups;
        private set => SetProperty(ref _logActionGroups, value);
    }
    public AsyncRelayCommand LoadLogsCommand { get; }
    public AsyncRelayCommand ApplyFilterCommand { get; }
    public AsyncRelayCommand ClearFiltersCommand { get; }

    public DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            if (_fromDate != value?.Date)
            {
                _filterRevision++;
                SetProperty(ref _fromDate, value?.Date);
            }
        }
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set
        {
            if (_toDate != value?.Date)
            {
                _filterRevision++;
                SetProperty(ref _toDate, value?.Date);
            }
        }
    }

    // Programmatic single filters still support the exact-action repository query.
    // The sidebar combines action keys against the current authorized date result.
    private readonly HashSet<string> _checkedActions = new(StringComparer.Ordinal);
    private IReadOnlyList<LogEntry> _dateRows = Array.Empty<LogEntry>();
    public long SelectionVersion { get; private set; }

    private void PublishFilterState()
    {
        SelectionVersion++;
        OnPropertyChanged(nameof(SelectionVersion));
    }

    private IEnumerable<LogActionFilterOption> Members(AuditActionCategory category) =>
        _logTypes.Where(item => item.ActionType.Length != 0 &&
            AuditLogPresentation.CategoryForAction(item.ActionType) == category);

    public bool? CheckState(LogActionFilterOption option)
    {
        if (option.Category is { } category)
        {
            var members = Members(category).ToArray();
            int chosen = members.Count(item => CheckState(item) == true);
            return chosen == 0 ? false : chosen == members.Length ? true : null;
        }
        if (option.ActionType.Length == 0)
            return _checkedActions.Count == 0 && SelectedFilter == AllActionsOption;
        if (_checkedActions.Count != 0)
            return _checkedActions.Contains(option.ActionType);
        return SelectedCategory is { } group
            ? AuditLogPresentation.CategoryForAction(option.ActionType) == group
            : SelectedLogType == option.ActionType;
    }

    public async Task ToggleActionAsync(LogActionFilterOption option)
    {
        RefreshPermissions();
        if (!CanLoadLogs) return;

        bool reload = SelectedFilter != AllActionsOption;
        var chosen = new HashSet<string>(_logTypes
            .Where(item => item.ActionType.Length > 0 && CheckState(item) == true)
            .Select(item => item.ActionType), StringComparer.Ordinal);
        if (option.Category is { } group)
        {
            var keys = Members(group).Select(item => item.ActionType).ToArray();
            if (keys.All(chosen.Contains)) chosen.ExceptWith(keys);
            else chosen.UnionWith(keys);
        }
        else if (option.ActionType.Length == 0) chosen.Clear();
        else if (!chosen.Add(option.ActionType)) chosen.Remove(option.ActionType);

        SelectedFilter = AllActionsOption;
        _checkedActions.Clear();
        _checkedActions.UnionWith(chosen);
        PublishFilterState();
        if (reload) await LoadAsync();
        else if (!HasError) ShowCheckedRows();
    }

    private void ShowCheckedRows()
    {
        Logs.Clear();
        foreach (var row in _dateRows)
            if (_checkedActions.Count == 0 || _checkedActions.Contains(row.ActionType))
                Logs.Add(row);
        StatusMessage = Logs.Count == 0
            ? CoreResources.MsgNoResults
            : string.Format(CultureInfo.CurrentCulture, CoreResources.MsgAuditEntriesLoaded, Logs.Count);
    }

    public LogActionFilterOption SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            var next = value ?? AllActionsOption;
            if (_selectedFilter == next && _checkedActions.Count == 0)
            {
                return;
            }

            _filterRevision++;
            _checkedActions.Clear();
            SetProperty(ref _selectedFilter, next);
            PublishFilterState();
            OnPropertyChanged(nameof(SelectedLogType));
            OnPropertyChanged(nameof(SelectedCategory));
        }
    }

    // Keep the existing exact-action API for callers and tests.
    public string SelectedLogType
    {
        get => SelectedFilter.ActionType;
        set
        {
            var raw = value?.Trim() ?? string.Empty;
            SelectedFilter = _logTypes.FirstOrDefault(option => option.ActionType == raw)
                ?? new LogActionFilterOption(raw, AuditLogPresentation.ForAction(raw));
        }
    }

    public AuditActionCategory? SelectedCategory => SelectedFilter.Category;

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
            _dateRows = Array.Empty<LogEntry>();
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
        _dateRows = Array.Empty<LogEntry>();
        var selection = SelectedFilter;
        var filterRevision = _filterRevision;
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
            var result = await QueryAsync(from, to, selection.ActionType);
            if (!IsCurrentSession(employee, revision))
            {
                RefreshPermissions();
                return;
            }

            // Do not publish results for filters edited while the query was running.
            if (filterRevision != _filterRevision)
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
            _dateRows = result.Value.Where(entry => Matches(entry, from, to, selection)).ToArray();
            ShowCheckedRows();
        }
        catch (Exception)
        {
            if (IsCurrentSession(employee, revision))
            {
                Logs.Clear();
                if (filterRevision == _filterRevision)
                {
                    ErrorMessage = CoreResources.LogServiceReadFailed;
                }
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

        // Whole-category filters have an empty action key. Use one authorized
        // all/date query, then match the category locally (no per-action requests).
        // The Core API accepts two date bounds, not open-ended queries.
        return string.IsNullOrEmpty(action)
            ? _logService.GetAllAsync()
            : _logService.GetByActionTypeAsync(action);
    }

    private static bool Matches(LogEntry entry, DateTime? from, DateTime? to, LogActionFilterOption selection)
    {
        if (selection.Category is { } category &&
            AuditLogPresentation.CategoryForAction(entry.ActionType) != category)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(selection.ActionType) &&
            !string.Equals(entry.ActionType, selection.ActionType, StringComparison.Ordinal))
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
        SelectedFilter = AllActionsOption;
    }

    private void ResetLogTypes()
    {
        _logTypes.Clear();
        _logTypes.Add(AllActionsOption);
        AddLogTypes(Enum.GetNames<LogActionType>());
    }

    private void AddLogTypes(IEnumerable<string> actions)
    {
        var known = new HashSet<string>(_logTypes.Select(option => option.ActionType), StringComparer.Ordinal);
        var changed = false;
        foreach (var action in actions.Where(value => !string.IsNullOrWhiteSpace(value))
                     .Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal))
        {
            if (known.Add(action))
            {
                _logTypes.Add(new LogActionFilterOption(action, AuditLogPresentation.ForAction(action)));
                changed = true;
            }
        }

        if (changed)
        {
            RebuildLogActionGroups();
        }
    }

    private void RebuildLogActionGroups()
    {
        var groups = _logTypes.Where(option => !string.IsNullOrEmpty(option.ActionType))
            .GroupBy(option => AuditLogPresentation.CategoryForAction(option.ActionType))
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                var display = AuditLogPresentation.ForCategory(group.Key);
                var all = new LogActionFilterOption(string.Empty,
                    new AuditActionDisplay(string.Empty, display.AllActionsName, display.Icon, false),
                    group.Key);
                return new LogActionFilterGroup(display, all,
                    Array.AsReadOnly(group.Where(option => !option.Presentation.IsError)
                        .OrderBy(option => option.DisplayName, StringComparer.Ordinal).ToArray()),
                    Array.AsReadOnly(group.Where(option => option.Presentation.IsError)
                        .OrderBy(option => option.DisplayName, StringComparer.Ordinal).ToArray()));
            }).ToArray();
        LogActionGroups = Array.AsReadOnly(groups);
    }

    private void RaiseCommandAvailability()
    {
        OnPropertyChanged(nameof(CanLoadLogs));
        LoadLogsCommand.RaiseCanExecuteChanged();
        ApplyFilterCommand.RaiseCanExecuteChanged();
        ClearFiltersCommand.RaiseCanExecuteChanged();
    }
}
