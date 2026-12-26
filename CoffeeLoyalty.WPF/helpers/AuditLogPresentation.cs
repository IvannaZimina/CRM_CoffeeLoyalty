using System;
using System.Text.RegularExpressions;
using System.Windows.Media;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.resources;

namespace CoffeeLoyalty.WPF.Helpers;

/// <summary>Presentation only: the action key remains the original persisted text.</summary>
public sealed record AuditActionDisplay(string ActionType, string DisplayName, Geometry Icon, bool IsError)
{
    public string ToolTipText => string.IsNullOrEmpty(ActionType)
        ? DisplayName
        : $"{DisplayName} ({ActionType})";
}

// UI categories are not persisted event identifiers or database values.
public enum AuditActionCategory
{
    Application,
    Authentication,
    Customers,
    LoyaltyCards,
    Drinks,
    Purchases,
    DataTransfer,
    Other
}

public sealed record AuditCategoryDisplay(
    AuditActionCategory Category, string DisplayName, string AllActionsName, Geometry Icon)
{
    public bool IsError => false;
}

/// <summary>One audit vocabulary for table rows and filter options. No database or query changes.</summary>
public static class AuditLogPresentation
{
    private static readonly Geometry All = CreateIcon("M4,5 H20 M7,12 H17 M10,19 H14");
    private static readonly Geometry Power = CreateIcon("M12,2 V12 M6,5 A9,9 0 1 0 18,5");
    private static readonly Geometry SignIn = CreateIcon("M11,4 H20 V20 H11 M3,12 H15 M11,8 L15,12 L11,16");
    private static readonly Geometry SignOut = CreateIcon("M13,4 H4 V20 H13 M9,12 H21 M17,8 L21,12 L17,16");
    private static readonly Geometry UserPlus = CreateIcon("M9,3 A4,4 0 1 1 9,11 A4,4 0 1 1 9,3 M2,21 V18 C2,14 5,13 9,13 C12,13 15,14 16,18 M19,10 V18 M15,14 H23");
    private static readonly Geometry UserEdit = CreateIcon("M8,3 A4,4 0 1 1 8,11 A4,4 0 1 1 8,3 M1,21 V18 C1,14 4,13 8,13 C10,13 11,13 13,14 M14,18 L20,12 L23,15 L17,21 L13,22 Z");
    private static readonly Geometry Award = CreateIcon("M12,2 A7,7 0 1 1 12,16 A7,7 0 1 1 12,2 M8,15 L5,22 L12,19 L19,22 L16,15");
    private static readonly Geometry Check = CreateIcon("M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 M7,12 L10.5,15.5 L17,8.5");
    private static readonly Geometry Blocked = CreateIcon("M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 M5,19 L19,5");
    private static readonly Geometry Warning = CreateIcon("M12,3 L22,21 H2 Z M12,9 V14 M12,17 V17.4");
    private static readonly Geometry Card = CreateIcon("M4,5 H20 Q22,5 22,7 V17 Q22,19 20,19 H4 Q2,19 2,17 V7 Q2,5 4,5 Z M2,10 H22 M6,15 H10");
    private static readonly Geometry Cart = CreateIcon("M2,3 H5 L8,16 H19 L22,7 H6 M10,20 A1,1 0 1 1 10,22 A1,1 0 1 1 10,20 M18,20 A1,1 0 1 1 18,22 A1,1 0 1 1 18,20");
    private static readonly Geometry Cup = CreateIcon("M3,8 H17 V15 Q17,20 10,20 Q3,20 3,15 Z M17,9 H20 Q23,9 23,12 Q23,15 17,15 M6,2 V5 M10,2 V5 M14,2 V5");
    private static readonly Geometry Export = CreateIcon("M4,14 V21 H20 V14 M12,3 V15 M7,10 L12,15 L17,10");
    private static readonly Geometry Import = CreateIcon("M4,14 V21 H20 V14 M12,15 V3 M7,8 L12,3 L17,8");
    private static readonly Geometry User = CreateIcon("M12,3 A4,4 0 1 1 12,11 A4,4 0 1 1 12,3 M4,21 V19 C4,15 7,14 12,14 C17,14 20,15 20,19 V21");
    private static readonly Geometry Transfer = CreateIcon("M3,7 H21 M17,3 L21,7 L17,11 M21,17 H3 M7,13 L3,17 L7,21");
    private static readonly Geometry History = CreateIcon("M5,3 H19 V21 H5 Z M8,7 H16 M8,12 H16 M8,17 H13");

    // Frozen geometries can safely be reused across WPF views and STA test hosts.
    private static Geometry CreateIcon(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }

    public static AuditActionDisplay ForAction(string? actionType)
    {
        // Match exact stored action names, including case; never parse unknown numbers as enums.
        var raw = actionType ?? string.Empty;
        if (raw.Length == 0)
            return new(raw, CoreResources.LblAllLogActions, All, false);

        var (label, icon, isError) = raw switch
        {
            nameof(LogActionType.LogStartup) => (CoreResources.LblAuditActionLogStartup, Power, false),
            nameof(LogActionType.ErrorStartup) => (CoreResources.LblAuditActionErrorStartup, Warning, true),
            nameof(LogActionType.LogLogin) => (CoreResources.LblAuditActionLogLogin, SignIn, false),
            nameof(LogActionType.LogLogout) => (CoreResources.LblAuditActionLogLogout, SignOut, false),
            nameof(LogActionType.ErrorLogin) => (CoreResources.LblAuditActionErrorLogin, Warning, true),
            nameof(LogActionType.LogCustomerRegistered) => (CoreResources.LblAuditActionLogCustomerRegistered, UserPlus, false),
            nameof(LogActionType.LogCustomerUpdated) => (CoreResources.LblAuditActionLogCustomerUpdated, UserEdit, false),
            nameof(LogActionType.LogCustomerCategoryChanged) => (CoreResources.LblAuditActionLogCustomerCategoryChanged, Award, false),
            nameof(LogActionType.LogCustomerActivated) => (CoreResources.LblAuditActionLogCustomerActivated, Check, false),
            nameof(LogActionType.LogCustomerDeactivated) => (CoreResources.LblAuditActionLogCustomerDeactivated, Blocked, false),
            nameof(LogActionType.ErrorCustomerAccessDenied) => (CoreResources.LblAuditActionErrorCustomerAccessDenied, Blocked, true),
            nameof(LogActionType.ErrorCustomerOperation) => (CoreResources.LblAuditActionErrorCustomerOperation, Warning, true),
            nameof(LogActionType.LogCardIssued) => (CoreResources.LblAuditActionLogCardIssued, Card, false),
            nameof(LogActionType.LogCardActivated) => (CoreResources.LblAuditActionLogCardActivated, Card, false),
            nameof(LogActionType.LogCardBlocked) => (CoreResources.LblAuditActionLogCardBlocked, Blocked, false),
            nameof(LogActionType.LogPurchase) => (CoreResources.LblAuditActionLogPurchase, Cart, false),
            nameof(LogActionType.ErrorPurchaseUnauthorized) => (CoreResources.LblAuditActionErrorPurchaseUnauthorized, Blocked, true),
            nameof(LogActionType.ErrorPurchaseForbidden) => (CoreResources.LblAuditActionErrorPurchaseForbidden, Blocked, true),
            nameof(LogActionType.ErrorPurchaseFailed) => (CoreResources.LblAuditActionErrorPurchaseFailed, Warning, true),
            nameof(LogActionType.DrinkCreated) => (CoreResources.LblAuditActionDrinkCreated, Cup, false),
            nameof(LogActionType.DrinkUpdated) => (CoreResources.LblAuditActionDrinkUpdated, Cup, false),
            nameof(LogActionType.DrinkActivated) => (CoreResources.LblAuditActionDrinkActivated, Check, false),
            nameof(LogActionType.DrinkDeactivated) => (CoreResources.LblAuditActionDrinkDeactivated, Blocked, false),
            nameof(LogActionType.AddDrinkValidationFailed) => (CoreResources.LblAuditActionAddDrinkValidationFailed, Warning, true),
            nameof(LogActionType.AddDrinkFailed) => (CoreResources.LblAuditActionAddDrinkFailed, Warning, true),
            nameof(LogActionType.UpdateDrinkValidationFailed) => (CoreResources.LblAuditActionUpdateDrinkValidationFailed, Warning, true),
            nameof(LogActionType.UpdateDrinkFailed) => (CoreResources.LblAuditActionUpdateDrinkFailed, Warning, true),
            nameof(LogActionType.SetDrinkActiveStatusFailed) => (CoreResources.LblAuditActionSetDrinkActiveStatusFailed, Warning, true),
            nameof(LogActionType.GetAllDrinksUnauthorized) => (CoreResources.LblAuditActionGetAllDrinksUnauthorized, Blocked, true),
            nameof(LogActionType.GetAllDrinksForbidden) => (CoreResources.LblAuditActionGetAllDrinksForbidden, Blocked, true),
            nameof(LogActionType.GetAvailableDrinksUnauthorized) => (CoreResources.LblAuditActionGetAvailableDrinksUnauthorized, Blocked, true),
            nameof(LogActionType.GetDrinkByIdUnauthorized) => (CoreResources.LblAuditActionGetDrinkByIdUnauthorized, Blocked, true),
            nameof(LogActionType.GetDrinksByTypeUnauthorized) => (CoreResources.LblAuditActionGetDrinksByTypeUnauthorized, Blocked, true),
            nameof(LogActionType.SearchDrinksUnauthorized) => (CoreResources.LblAuditActionSearchDrinksUnauthorized, Blocked, true),
            nameof(LogActionType.AddDrinkUnauthorized) => (CoreResources.LblAuditActionAddDrinkUnauthorized, Blocked, true),
            nameof(LogActionType.AddDrinkForbidden) => (CoreResources.LblAuditActionAddDrinkForbidden, Blocked, true),
            nameof(LogActionType.UpdateDrinkUnauthorized) => (CoreResources.LblAuditActionUpdateDrinkUnauthorized, Blocked, true),
            nameof(LogActionType.UpdateDrinkForbidden) => (CoreResources.LblAuditActionUpdateDrinkForbidden, Blocked, true),
            nameof(LogActionType.SetDrinkActiveStatusUnauthorized) => (CoreResources.LblAuditActionSetDrinkActiveStatusUnauthorized, Blocked, true),
            nameof(LogActionType.SetDrinkActiveStatusForbidden) => (CoreResources.LblAuditActionSetDrinkActiveStatusForbidden, Blocked, true),
            nameof(LogActionType.LogExportCsv) => (CoreResources.CsvAuditExportLabel, Export, false),
            nameof(LogActionType.LogImportCsv) => (CoreResources.CsvAuditImportLabel, Import, false),
            nameof(LogActionType.LogExportJson) => (CoreResources.LblAuditActionLogExportJson, Export, false),
            nameof(LogActionType.ErrorExportInvalidPath) => (CoreResources.LblAuditActionErrorExportInvalidPath, Warning, true),
            nameof(LogActionType.ErrorExportJson) => (CoreResources.LblAuditActionErrorExportJson, Warning, true),
            nameof(LogActionType.LogImportJson) => (CoreResources.LblAuditActionLogImportJson, Import, false),
            nameof(LogActionType.ErrorImportValidation) => (CoreResources.LblAuditActionErrorImportValidation, Warning, true),
            nameof(LogActionType.ErrorImportCancelled) => (CoreResources.LblAuditActionErrorImportCancelled, Blocked, true),
            nameof(LogActionType.ErrorImportJson) => (CoreResources.LblAuditActionErrorImportJson, Warning, true),
            nameof(LogActionType.ErrorAccessDenied) => (CoreResources.LblAuditActionErrorAccessDenied, Blocked, true),
            _ => (HumanizeAction(raw), IsErrorLike(raw) ? Warning : History, IsErrorLike(raw))
        };

        return new(raw, label, icon, isError);
    }

    // Match persisted names exactly; do not classify unknown historical strings
    // by a loose prefix or treat numeric strings as enum values.
    public static AuditActionCategory CategoryForAction(string? actionType) => actionType switch
    {
        nameof(LogActionType.LogStartup) or
        nameof(LogActionType.ErrorStartup) => AuditActionCategory.Application,
        nameof(LogActionType.LogLogin) or
        nameof(LogActionType.LogLogout) or
        nameof(LogActionType.ErrorLogin) => AuditActionCategory.Authentication,
        nameof(LogActionType.LogCustomerRegistered) or
        nameof(LogActionType.LogCustomerUpdated) or
        nameof(LogActionType.LogCustomerCategoryChanged) or
        nameof(LogActionType.LogCustomerActivated) or
        nameof(LogActionType.LogCustomerDeactivated) or
        nameof(LogActionType.ErrorCustomerAccessDenied) or
        nameof(LogActionType.ErrorCustomerOperation) => AuditActionCategory.Customers,
        nameof(LogActionType.LogCardIssued) or
        nameof(LogActionType.LogCardActivated) or
        nameof(LogActionType.LogCardBlocked) => AuditActionCategory.LoyaltyCards,
        nameof(LogActionType.DrinkCreated) or
        nameof(LogActionType.DrinkUpdated) or
        nameof(LogActionType.DrinkActivated) or
        nameof(LogActionType.DrinkDeactivated) or
        nameof(LogActionType.AddDrinkValidationFailed) or
        nameof(LogActionType.AddDrinkFailed) or
        nameof(LogActionType.UpdateDrinkValidationFailed) or
        nameof(LogActionType.UpdateDrinkFailed) or
        nameof(LogActionType.SetDrinkActiveStatusFailed) or
        nameof(LogActionType.GetAllDrinksUnauthorized) or
        nameof(LogActionType.GetAllDrinksForbidden) or
        nameof(LogActionType.GetAvailableDrinksUnauthorized) or
        nameof(LogActionType.GetDrinkByIdUnauthorized) or
        nameof(LogActionType.GetDrinksByTypeUnauthorized) or
        nameof(LogActionType.SearchDrinksUnauthorized) or
        nameof(LogActionType.AddDrinkUnauthorized) or
        nameof(LogActionType.AddDrinkForbidden) or
        nameof(LogActionType.UpdateDrinkUnauthorized) or
        nameof(LogActionType.UpdateDrinkForbidden) or
        nameof(LogActionType.SetDrinkActiveStatusUnauthorized) or
        nameof(LogActionType.SetDrinkActiveStatusForbidden) => AuditActionCategory.Drinks,
        nameof(LogActionType.LogPurchase) or
        nameof(LogActionType.ErrorPurchaseUnauthorized) or
        nameof(LogActionType.ErrorPurchaseForbidden) or
        nameof(LogActionType.ErrorPurchaseFailed) => AuditActionCategory.Purchases,
        nameof(LogActionType.LogExportCsv) or
        nameof(LogActionType.LogImportCsv) or
        nameof(LogActionType.LogExportJson) or
        nameof(LogActionType.ErrorExportInvalidPath) or
        nameof(LogActionType.ErrorExportJson) or
        nameof(LogActionType.LogImportJson) or
        nameof(LogActionType.ErrorImportValidation) or
        nameof(LogActionType.ErrorImportCancelled) or
        nameof(LogActionType.ErrorImportJson) or
        nameof(LogActionType.ErrorAccessDenied) => AuditActionCategory.DataTransfer,
        _ => AuditActionCategory.Other
    };

    public static AuditCategoryDisplay ForCategory(AuditActionCategory category)
    {
        var (label, allLabel, icon) = category switch
        {
            AuditActionCategory.Application => (CoreResources.LblAuditGroupApplication, CoreResources.LblAuditGroupApplicationAll, Power),
            AuditActionCategory.Authentication => (CoreResources.LblAuditGroupAuthentication, CoreResources.LblAuditGroupAuthenticationAll, SignIn),
            AuditActionCategory.Customers => (CoreResources.LblAuditGroupCustomers, CoreResources.LblAuditGroupCustomersAll, User),
            AuditActionCategory.LoyaltyCards => (CoreResources.LblAuditGroupLoyaltyCards, CoreResources.LblAuditGroupLoyaltyCardsAll, Card),
            AuditActionCategory.Drinks => (CoreResources.LblAuditGroupDrinks, CoreResources.LblAuditGroupDrinksAll, Cup),
            AuditActionCategory.Purchases => (CoreResources.LblAuditGroupPurchases, CoreResources.LblAuditGroupPurchasesAll, Cart),
            AuditActionCategory.DataTransfer => (CoreResources.LblAuditGroupDataTransfer, CoreResources.LblAuditGroupDataTransferAll, Transfer),
            AuditActionCategory.Other => (CoreResources.LblAuditGroupOther, CoreResources.LblAuditGroupOtherAll, History),
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };
        return new(category, label, allLabel, icon);
    }

    public static string ForObjectType(string? objectType)
    {
        if (string.IsNullOrWhiteSpace(objectType))
            return "—";

        return objectType.ToUpperInvariant() switch
        {
            "EMPLOYEE" or "EMPLOYEES" => CoreResources.LblAuditObjectEmployee,
            "CUSTOMER" or "CUSTOMERS" => CoreResources.LblAuditObjectCustomer,
            "CARD" or "CARDS" or "LOYALTYCARD" or "LOYALTYCARDS" => CoreResources.LblAuditObjectLoyaltyCard,
            "DRINK" or "DRINKS" => CoreResources.LblAuditObjectDrink,
            "PURCHASE" or "PURCHASES" => CoreResources.LblAuditObjectPurchase,
            "CATEGORY" or "CATEGORIES" or "LOYALTYCATEGORY" => CoreResources.LblAuditObjectLoyaltyCategory,
            "DATATRANSFER" or "DATA_TRANSFER" => CoreResources.LblAuditObjectDataTransfer,
            "SYSTEM" => CoreResources.LblAuditObjectSystem,
            _ => Humanize(objectType)
        };
    }

    private static bool IsErrorLike(string raw) =>
        raw.StartsWith("Error", StringComparison.Ordinal) ||
        raw.EndsWith("Failed", StringComparison.Ordinal) ||
        raw.EndsWith("Unauthorized", StringComparison.Ordinal) ||
        raw.EndsWith("Forbidden", StringComparison.Ordinal);

    private static string HumanizeAction(string raw)
    {
        var label = raw.StartsWith("Log", StringComparison.Ordinal) && raw.Length > 3 && char.IsUpper(raw[3])
            ? raw[3..]
            : raw;
        return Humanize(label);
    }

    // Unknown historical names stay meaningful and retain their exact raw key in the tooltip.
    private static string Humanize(string text)
    {
        var label = Regex.Replace(text.Replace('_', ' '), @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
        label = Regex.Replace(label, @"\s+", " ").Trim();
        return string.IsNullOrEmpty(label) ? text : label;
    }
}
