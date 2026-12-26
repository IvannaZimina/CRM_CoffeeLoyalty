using System;
using System.Collections.Generic;
using System.Globalization;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Helpers;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;

namespace CoffeeLoyalty.WPF.ViewModels;

public sealed record SettingsInfoRow(string Label, string Value);

public sealed record SettingsBonusRule(string Label, string Highlight, string Description);
public sealed record SettingsPlannedTier(string Name, string Spending);

// Displays actual session and application information without modifying Core rules.
public sealed class SettingsViewModel : ViewModelBase
{
    private readonly IAuthService _authService;

    public SettingsViewModel(IAuthService authService)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
    }

    public bool CanViewSettings => GetAuthorizedEmployee() is not null;

    public IReadOnlyList<SettingsInfoRow> SessionDetails
    {
        get
        {
            var employee = GetAuthorizedEmployee();
            return employee is null
                ? Array.Empty<SettingsInfoRow>()
                : new SettingsInfoRow[]
                {
                    new(CoreResources.LblRole, CoreResources.EmployeeRoleManager),
                    new(CoreResources.LblUser, employee.EmployeeName)
                };
        }
    }

    public IReadOnlyList<SettingsInfoRow> ApplicationDetails =>
        !CanViewSettings
            ? Array.Empty<SettingsInfoRow>()
            : new SettingsInfoRow[]
            {
                new(CoreResources.LblSettingsApplication, CoreResources.TitleApplication),
                new(CoreResources.LblSettingsStorage, CoreResources.SettingsStorageValue),
                new(CoreResources.LblSettingsVersion, typeof(SettingsViewModel).Assembly.GetName().Version?.ToString() ?? string.Empty)
            };

    public IReadOnlyList<SettingsBonusRule> LoyaltyDetails =>
        !CanViewSettings
            ? Array.Empty<SettingsBonusRule>()
            : new SettingsBonusRule[]
            {
                new(CoreResources.LblSettingsAccrual, string.Format(
                    CultureInfo.GetCultureInfo("en-GB"), CoreResources.SettingsAccrualHighlight,
                    BonusCalculationHelper.PointsPerEuro), CoreResources.SettingsAccrualDescription),
                new(CoreResources.LblSettingsRedemption, string.Format(
                    CultureInfo.GetCultureInfo("en-GB"), CoreResources.SettingsRedemptionHighlight,
                    BonusCalculationHelper.EuroDiscountPerBonusPoint), CoreResources.SettingsRedemptionDescription)
            };

    public string LoyaltyEligibility => CanViewSettings ? CoreResources.SettingsEligibilityValue : string.Empty;

    // These are documented future thresholds, not active progression rules.
    public IReadOnlyList<SettingsPlannedTier> PlannedTiers =>
        !CanViewSettings
            ? Array.Empty<SettingsPlannedTier>()
            : new SettingsPlannedTier[]
            {
                new(CoreResources.SettingsBasicTierName, CoreResources.SettingsBasicTierThreshold),
                new(CoreResources.SettingsSilverTierName, CoreResources.SettingsSilverTierThreshold),
                new(CoreResources.SettingsGoldTierName, CoreResources.SettingsGoldTierThreshold)
            };

    // Called at section activation and when the employee session is cleared.
    public void RefreshPermissions()
    {
        OnPropertyChanged(nameof(CanViewSettings));
        OnPropertyChanged(nameof(SessionDetails));
        OnPropertyChanged(nameof(ApplicationDetails));
        OnPropertyChanged(nameof(LoyaltyDetails));
        OnPropertyChanged(nameof(LoyaltyEligibility));
        OnPropertyChanged(nameof(PlannedTiers));
    }

    private Employee? GetAuthorizedEmployee()
    {
        var employee = _authService.CurrentEmployee;
        return employee is { Id: > 0, IsActive: true, EmployeeRole: UserRole.Manager } &&
            _authService.IsAuthenticated && _authService.HasPermission(UserRole.Manager)
            ? employee : null;
    }
}
