using CoffeeLoyalty.Core.DTOs;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;
using Xunit;
using Xunit.Abstractions;

namespace CoffeeLoyalty.Core.Tests;

// Verifies that invalid domain model inputs and failure results throw expected exceptions
// whose messages come from localized CoreResources strings rather than hardcoded text.
public class TrackAResourceTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    // Tests validation exceptions and localized resource message mapping across Track A models and OperationResult.
    [Fact]
    public void InvalidDomainValues_UseResourceMessages()
    {
        // Act & Assert: blank category name throws ArgumentException with ValCategoryNameRequired message.
        var categoryError = Assert.Throws<ArgumentException>(
            () => new CustomerCategory(" "));

        Assert.Contains(
            CoreResources.ValCategoryNameRequired,
            categoryError.Message);

        // Act & Assert: blank customer name throws ArgumentException with ValCustomerNameRequired message.
        var customerError = Assert.Throws<ArgumentException>(
            () => new Customer(1, " "));

        Assert.Contains(
            CoreResources.ValCustomerNameRequired,
            customerError.Message);

        // Act & Assert: non-positive customerId on LoyaltyCard throws ArgumentOutOfRangeException with ValCardCustomerIdPositive message.
        var cardError = Assert.Throws<ArgumentOutOfRangeException>(
            () => new LoyaltyCard(0));

        Assert.Contains(
            CoreResources.ValCardCustomerIdPositive,
            cardError.Message);

        // Act & Assert: blank employee name throws ArgumentException with ValEmployeeNameRequired message.
        var employeeError = Assert.Throws<ArgumentException>(
            () => new Employee(" ", UserRole.Cashier));

        Assert.Contains(
            CoreResources.ValEmployeeNameRequired,
            employeeError.Message);

        // Act & Assert: blank log objectType throws ArgumentException with ValLogObjectTypeRequired message.
        var logError = Assert.Throws<ArgumentException>(
            () => new LogEntry(" ", "Created", "Test"));

        Assert.Contains(
            CoreResources.ValLogObjectTypeRequired,
            logError.Message);

        // Act & Assert: empty failure message on OperationResult throws ArgumentException with ErrorResultFailureMessageRequired message.
        var resultError = Assert.Throws<ArgumentException>(
            () => OperationResult.Failure(""));

        Assert.Contains(
            CoreResources.ErrorResultFailureMessageRequired,
            resultError.Message);

        // Print summary table of all validated resource error messages to test output.
        _output.WriteLine(TestReportTableBuilder.Build("Track A Resource Messages Check",
        [
            ("CustomerCategory blank name", categoryError.GetType().Name, "RESOURCE MATCHED OK"),
            ("Customer blank name", customerError.GetType().Name, "RESOURCE MATCHED OK"),
            ("LoyaltyCard id <= 0", cardError.GetType().Name, "RESOURCE MATCHED OK"),
            ("Employee blank name", employeeError.GetType().Name, "RESOURCE MATCHED OK"),
            ("LogEntry blank objectType", logError.GetType().Name, "RESOURCE MATCHED OK"),
            ("OperationResult empty error", resultError.GetType().Name, "RESOURCE MATCHED OK")
        ]));
    }
}