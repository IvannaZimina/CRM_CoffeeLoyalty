using System;
using System.Linq;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Helpers;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.ViewModels;

public sealed class AuditLogPresentationTests
{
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
    public void AllActionsOptionKeepsEmptyFilterKey()
    {
        var display = AuditLogPresentation.ForAction(string.Empty);
        Assert.Empty(display.ActionType);
        Assert.Equal(CoreResources.LblAllLogActions, display.DisplayName);
        Assert.False(display.IsError);
    }
}
