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

    public IReadOnlyList<SettingsInfoRow> LoyaltyDetails =>
        !CanViewSettings
            ? Array.Empty<SettingsInfoRow>()
            : new SettingsInfoRow[]
            {
                new(CoreResources.LblSettingsAccrual, string.Format(
                    CultureInfo.GetCultureInfo("en-GB"), CoreResources.SettingsAccrualValue,
                    BonusCalculationHelper.PointsPerEuro)),
                new(CoreResources.LblSettingsRedemption, string.Format(
                    CultureInfo.GetCultureInfo("en-GB"), CoreResources.SettingsRedemptionValue,
                    BonusCalculationHelper.EuroDiscountPerBonusPoint)),
                new(CoreResources.LblSettingsEligibility, CoreResources.SettingsEligibilityValue),
                new(CoreResources.LblSettingsCategories, CoreResources.SettingsCategoriesValue)
            };

    // Called at section activation and when the employee session is cleared.
    public void RefreshPermissions()
    {
        OnPropertyChanged(nameof(CanViewSettings));
        OnPropertyChanged(nameof(SessionDetails));
        OnPropertyChanged(nameof(ApplicationDetails));
        OnPropertyChanged(nameof(LoyaltyDetails));
    }

    private Employee? GetAuthorizedEmployee()
    {
        var employee = _authService.CurrentEmployee;
        return employee is { Id: > 0, IsActive: true, EmployeeRole: UserRole.Manager } &&
            _authService.IsAuthenticated && _authService.HasPermission(UserRole.Manager)
            ? employee : null;
    }
}
