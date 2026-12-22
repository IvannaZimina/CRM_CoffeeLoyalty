using System.Globalization;
using System.Reflection;
using CoffeeLoyalty.Core.resources;

namespace CoffeeLoyalty.Core.Tests;

public class CoreResourcesTests
{
    [Fact]
    public void RequiredUiResources_ResolveExpectedEnglishText()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var expected = new Dictionary<string, string>
        {
            [nameof(CoreResources.TitleWelcome)] = "Welcome to CoffeeLoyalty",
            [nameof(CoreResources.BtnLogin)] = "Log in",
            [nameof(CoreResources.BtnLogout)] = "Log out",
            [nameof(CoreResources.EmployeeRoleCashier)] = "Cashier",
            [nameof(CoreResources.EmployeeRoleManager)] = "Manager",
            [nameof(CoreResources.NavCustomers)] = "Customers",
            [nameof(CoreResources.NavImportExport)] = "Import / Export",
            [nameof(CoreResources.LblPassword)] = "Password",
            [nameof(CoreResources.StatusActive)] = "Active",
            [nameof(CoreResources.DlgConfirmDeactivate)] = "Are you sure you want to deactivate this item?",
            [nameof(CoreResources.TitleApplication)] = "CoffeeLoyalty",
            [nameof(CoreResources.BtnSearch)] = "Search",
            [nameof(CoreResources.BtnActivate)] = "Activate",
            [nameof(CoreResources.BtnImportData)] = "Import Data",
            [nameof(CoreResources.BtnExportData)] = "Export Data",
            [nameof(CoreResources.LblBirthDate)] = "Date of birth",
            [nameof(CoreResources.LblPrice)] = "Price",
            [nameof(CoreResources.LblDrink)] = "Drink",
            [nameof(CoreResources.LblCategory)] = "Category",
            [nameof(CoreResources.LblUnitPrice)] = "Unit price",
            [nameof(CoreResources.LblEmployee)] = "Employee",
            [nameof(CoreResources.LblObjectType)] = "Object type",
            [nameof(CoreResources.LblObjectId)] = "Object ID",
            [nameof(CoreResources.LblActionType)] = "Action type",
            [nameof(CoreResources.LblFilePath)] = "File path",
            [nameof(CoreResources.TitleConfirmation)] = "Confirmation",
            [nameof(CoreResources.TitleError)] = "Error",
            [nameof(CoreResources.TitleInformation)] = "Information",
            [nameof(CoreResources.StatusAvailable)] = "Available",
            [nameof(CoreResources.StatusUnavailable)] = "Unavailable",
            [nameof(CoreResources.MsgNoResults)] = "No results found.",
        };

        foreach (var (key, value) in expected)
        {
            Assert.Equal(value, CoreResources.ResourceManager.GetString(key, culture));
        }
    }

    [Fact]
    public void StronglyTypedTextResources_AreNotMissingOrEmpty()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var properties = typeof(CoreResources)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(property => property.PropertyType == typeof(string))
            .ToArray();

        Assert.NotEmpty(properties);

        foreach (var property in properties)
        {
            Assert.False(
                string.IsNullOrWhiteSpace(CoreResources.ResourceManager.GetString(property.Name, culture)),
                $"Missing or empty English resource: {property.Name}");

            Assert.False(
                string.IsNullOrWhiteSpace(property.GetValue(null) as string),
                $"Missing or empty typed resource: {property.Name}");
        }
    }
}
