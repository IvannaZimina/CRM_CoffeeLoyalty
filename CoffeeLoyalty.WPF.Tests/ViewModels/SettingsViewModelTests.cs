using System;
using System.Collections.Generic;
using System.Globalization;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Helpers;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.ViewModels;
using Moq;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class SettingsViewModelTests
{
    [Fact]
    public void ConstructorRejectsNullAuthService()
    {
        Assert.Throws<ArgumentNullException>(() => new SettingsViewModel(null!));
    }

    [Fact]
    public void ManagerSeesOnlyCurrentSessionAndActualApplicationInformation()
    {
        var auth = CreateAuth(CreateEmployee(UserRole.Manager));
        var vm = new SettingsViewModel(auth.Object);

        Assert.True(vm.CanViewSettings);
        Assert.Equal<SettingsInfoRow>(new SettingsInfoRow[]
        {
            new(CoreResources.LblRole, CoreResources.EmployeeRoleManager),
            new(CoreResources.LblUser, "manager_test")
        }, vm.SessionDetails);
        Assert.Equal<SettingsInfoRow>(new SettingsInfoRow[]
        {
            new(CoreResources.LblSettingsApplication, CoreResources.TitleApplication),
            new(CoreResources.LblSettingsStorage, CoreResources.SettingsStorageValue),
            new(CoreResources.LblSettingsVersion, typeof(SettingsViewModel).Assembly.GetName().Version!.ToString())
        }, vm.ApplicationDetails);
        Assert.All(vm.SessionDetails, row => Assert.DoesNotContain("not_a_real_password", row.Value));
    }

    [Fact]
    public void LoyaltyRatesComeFromCoreAndUseEnglishDecimalFormatting()
    {
        var savedCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");
            var vm = new SettingsViewModel(CreateAuth(CreateEmployee(UserRole.Manager)).Object);
            var english = CultureInfo.GetCultureInfo("en-GB");
            Assert.Equal<SettingsBonusRule>(new SettingsBonusRule[]
            {
                new(CoreResources.LblSettingsAccrual, string.Format(english, CoreResources.SettingsAccrualHighlight,
                    BonusCalculationHelper.PointsPerEuro), CoreResources.SettingsAccrualDescription),
                new(CoreResources.LblSettingsRedemption, string.Format(english, CoreResources.SettingsRedemptionHighlight,
                    BonusCalculationHelper.EuroDiscountPerBonusPoint), CoreResources.SettingsRedemptionDescription)
            }, vm.LoyaltyDetails);
            Assert.Equal(CoreResources.SettingsEligibilityValue, vm.LoyaltyEligibility);
            Assert.Contains(BonusCalculationHelper.EuroDiscountPerBonusPoint.ToString("0.00", english),
                vm.LoyaltyDetails[1].Highlight);
        }
        finally
        {
            CultureInfo.CurrentCulture = savedCulture;
        }
    }

    [Fact]
    public void PlannedTiersStaySeparateFromCurrentRules()
    {
        var vm = new SettingsViewModel(CreateAuth(CreateEmployee(UserRole.Manager)).Object);
        Assert.Equal<SettingsPlannedTier>(new[]
        {
            new SettingsPlannedTier("Basic (General)", "Below €50"),
            new SettingsPlannedTier("Silver", "€50 – €100 inclusive"),
            new SettingsPlannedTier("Gold", "Above €100")
        }, vm.PlannedTiers);
        Assert.Equal("Automatic upgrades disabled", CoreResources.SettingsTierUpgradeStatus);
        Assert.Equal("All tiers currently earn points at the same rate.", CoreResources.SettingsTierRateNote);
    }

    [Theory]
    [InlineData(UserRole.Cashier, true, true, true, 1)]
    [InlineData(UserRole.Manager, true, false, true, 1)]
    [InlineData(UserRole.Manager, true, true, false, 1)]
    [InlineData(UserRole.Manager, false, true, true, 1)]
    [InlineData(UserRole.Manager, true, true, true, 0)]
    public void UnauthorizedSessionCannotReadSettings(
        UserRole role, bool active, bool authenticated, bool permitted, int id)
    {
        var employee = CreateEmployee(role, active, id);
        var vm = new SettingsViewModel(CreateAuth(employee, authenticated, permitted).Object);

        Assert.False(vm.CanViewSettings);
        Assert.Empty(vm.SessionDetails);
        Assert.Empty(vm.ApplicationDetails);
        Assert.Empty(vm.LoyaltyDetails);
        Assert.Empty(vm.PlannedTiers);
        Assert.Empty(vm.LoyaltyEligibility);
    }

    [Fact]
    public void MissingEmployeeCannotReadSettings()
    {
        var vm = new SettingsViewModel(CreateAuth(null, false, false).Object);
        Assert.False(vm.CanViewSettings);
        Assert.Empty(vm.SessionDetails);
        Assert.Empty(vm.ApplicationDetails);
        Assert.Empty(vm.LoyaltyDetails);
        Assert.Empty(vm.PlannedTiers);
        Assert.Empty(vm.LoyaltyEligibility);
    }

    [Fact]
    public void RefreshPermissionsUpdatesAllBindingsAcrossSessionChanges()
    {
        Employee? actor = CreateEmployee(UserRole.Manager);
        var auth = new Mock<IAuthService>();
        auth.SetupGet(service => service.CurrentEmployee).Returns(() => actor);
        auth.SetupGet(service => service.IsAuthenticated).Returns(() => actor is not null);
        auth.Setup(service => service.HasPermission(UserRole.Manager))
            .Returns(() => actor?.EmployeeRole == UserRole.Manager);
        var vm = new SettingsViewModel(auth.Object);
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.NotEmpty(vm.SessionDetails);

        actor = null;
        vm.RefreshPermissions();
        Assert.False(vm.CanViewSettings);
        Assert.Empty(vm.SessionDetails);
        Assert.Empty(vm.ApplicationDetails);
        Assert.Empty(vm.LoyaltyDetails);
        Assert.Empty(vm.PlannedTiers);
        Assert.Empty(vm.LoyaltyEligibility);
        Assert.Contains(nameof(SettingsViewModel.CanViewSettings), changes);
        Assert.Contains(nameof(SettingsViewModel.SessionDetails), changes);
        Assert.Contains(nameof(SettingsViewModel.ApplicationDetails), changes);
        Assert.Contains(nameof(SettingsViewModel.LoyaltyDetails), changes);
        Assert.Contains(nameof(SettingsViewModel.LoyaltyEligibility), changes);
        Assert.Contains(nameof(SettingsViewModel.PlannedTiers), changes);

        actor = new Employee("another_manager", UserRole.Manager, "not_a_real_password", true) { Id = 2 };
        vm.RefreshPermissions();
        Assert.True(vm.CanViewSettings);
        Assert.Contains(vm.SessionDetails, row => row.Value == "another_manager");
        Assert.DoesNotContain(vm.SessionDetails, row => row.Value == "manager_test");
    }

    private static Employee CreateEmployee(UserRole role, bool active = true, int id = 1) =>
        new("manager_test", role, role == UserRole.Manager ? "not_a_real_password" : null, active) { Id = id };

    private static Mock<IAuthService> CreateAuth(Employee? employee, bool authenticated = true, bool permitted = true)
    {
        var auth = new Mock<IAuthService>(MockBehavior.Strict);
        auth.SetupGet(s => s.CurrentEmployee).Returns(employee);
        auth.SetupGet(s => s.IsAuthenticated).Returns(authenticated);
        auth.Setup(s => s.HasPermission(UserRole.Manager)).Returns(permitted);
        return auth;
    }
}
