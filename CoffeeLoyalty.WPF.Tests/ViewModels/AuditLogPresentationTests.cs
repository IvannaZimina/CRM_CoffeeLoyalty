using System;
using System.Linq;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.WPF.Converters;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Helpers;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class AuditLogPresentationTests
{
    [Theory]
    [InlineData(12, UserRole.Manager, "12 (Manager)")]
    [InlineData(45, UserRole.Cashier, "45 (Cashier)")]
    [InlineData(18, null, "18")]
    [InlineData(null, null, "—")]
    public void EmployeeColumnShowsIdAndCurrentRoleWhenAvailable(int? id, UserRole? role, string expected)
    {
        var entry = new LogEntry("EMPLOYEES", "LogLogin", "Test", employeeId: id)
        {
            CurrentEmployeeRole = role
        };
        var actual = new AuditEmployeeDisplayConverter().Convert(entry, typeof(string), null!,
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EveryKnownActionHasDistinctReadableLabelAndFrozenGeometry()
    {
        var names = Enum.GetNames<LogActionType>();
        var displays = names.Select(AuditLogPresentation.ForAction).ToArray();

        Assert.Equal(names, displays.Select(display => display.ActionType).ToArray());
        Assert.Equal(names.Length, displays.Select(display => display.DisplayName).Distinct().Count());
        Assert.All(displays, display =>
        {
            Assert.NotEqual(display.ActionType, display.DisplayName);
            Assert.False(string.IsNullOrWhiteSpace(display.DisplayName));
            Assert.Contains(display.ActionType, display.ToolTipText);
            Assert.True(display.Icon.IsFrozen);
            Assert.False(display.Icon.Bounds.IsEmpty);
        });
    }

    [Theory]
    [InlineData("LogLogin", "Signed in", false)]
    [InlineData("LogLogout", "Signed out", false)]
    [InlineData("LogPurchase", "Purchase completed", false)]
    [InlineData("LogCardIssued", "Card issued", false)]
    [InlineData("DrinkUpdated", "Drink updated", false)]
    [InlineData("ErrorLogin", "Sign-in failed", true)]
    [InlineData("AddDrinkValidationFailed", "New drink validation failed", true)]
    [InlineData("HistoricalCustomEvent", "Historical Custom Event", false)]
    [InlineData("LogLegacyCustom", "Legacy Custom", false)]
    [InlineData("ErrorLegacy", "Error Legacy", true)]
    [InlineData("404", "404", false)]
    public void ActionLabelsPreserveExactKeys(string raw, string label, bool isError)
    {
        var display = AuditLogPresentation.ForAction(raw);
        Assert.Equal(raw, display.ActionType);
        Assert.Equal(label, display.DisplayName);
        Assert.Equal(isError, display.IsError);
        Assert.Contains(raw, display.ToolTipText);
    }

    [Theory]
    [InlineData("EMPLOYEES", "Employee")]
    [InlineData("Customer", "Customer")]
    [InlineData("CARDS", "Loyalty card")]
    [InlineData("DRINKS", "Drink")]
    [InlineData("Purchase", "Purchase")]
    [InlineData("CATEGORIES", "Loyalty category")]
    [InlineData("DataTransfer", "Data transfer")]
    [InlineData("System", "System")]
    [InlineData("LegacyObject", "Legacy Object")]
    [InlineData(null, "—")]
    public void ObjectTypesHaveReadableLabels(string? raw, string label)
    {
        Assert.Equal(label, AuditLogPresentation.ForObjectType(raw));
    }

    [Fact]
    public void KnownActionsUseTheSevenExplicitCategories()
    {
        var groups = Enum.GetNames<LogActionType>()
            .GroupBy(AuditLogPresentation.CategoryForAction)
            .ToDictionary(group => group.Key, group => group.Count());
        Assert.Equal(7, groups.Count);
        Assert.Equal(2, groups[AuditActionCategory.Application]);
        Assert.Equal(3, groups[AuditActionCategory.Authentication]);
        Assert.Equal(7, groups[AuditActionCategory.Customers]);
        Assert.Equal(3, groups[AuditActionCategory.LoyaltyCards]);
        Assert.Equal(21, groups[AuditActionCategory.Drinks]);
        Assert.Equal(4, groups[AuditActionCategory.Purchases]);
        Assert.Equal(10, groups[AuditActionCategory.DataTransfer]);

        Assert.All(Enum.GetValues<AuditActionCategory>(), category =>
        {
            var display = AuditLogPresentation.ForCategory(category);
            Assert.Equal(category, display.Category);
            Assert.NotEmpty(display.DisplayName);
            Assert.NotEmpty(display.AllActionsName);
            Assert.True(display.Icon.IsFrozen);
            Assert.False(display.Icon.Bounds.IsEmpty);
        });
    }

    [Theory]
    [InlineData("LogStartup", AuditActionCategory.Application)]
    [InlineData("ErrorLogin", AuditActionCategory.Authentication)]
    [InlineData("LogCustomerCategoryChanged", AuditActionCategory.Customers)]
    [InlineData("LogCardBlocked", AuditActionCategory.LoyaltyCards)]
    [InlineData("GetDrinksByTypeUnauthorized", AuditActionCategory.Drinks)]
    [InlineData("ErrorPurchaseForbidden", AuditActionCategory.Purchases)]
    [InlineData("ErrorAccessDenied", AuditActionCategory.DataTransfer)]
    [InlineData("DrinkCreatedLegacy", AuditActionCategory.Other)]
    [InlineData("drinkcreated", AuditActionCategory.Other)]
    [InlineData("20", AuditActionCategory.Other)]
    [InlineData(" LogLogin", AuditActionCategory.Other)]
    [InlineData("ErrorLegacy", AuditActionCategory.Other)]
    public void CategoriesMatchExactPersistedNames(string action, AuditActionCategory expected)
    {
        Assert.Equal(expected, AuditLogPresentation.CategoryForAction(action));
    }

    [Fact]
    public void AllActionsOptionKeepsEmptyFilterKey()
    {
        var display = AuditLogPresentation.ForAction(string.Empty);
        Assert.Empty(display.ActionType);
        Assert.Equal(CoreResources.LblAllLogActions, display.DisplayName);
        Assert.False(display.IsError);
    }
}
