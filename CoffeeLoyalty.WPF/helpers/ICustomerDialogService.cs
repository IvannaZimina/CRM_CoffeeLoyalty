using System;

namespace CoffeeLoyalty.WPF.Helpers;

// A detached input draft: the dialog never edits a customer from the grid directly.
public sealed record CustomerInput(string CustomerName, DateOnly? BirthDate);

// The WPF dialog adapter will be implemented with CustomerDialogWindow in #110.
public interface ICustomerDialogService
{
    // Null initial input means create; a null result means cancel.
    CustomerInput? ShowEditor(CustomerInput? initial);
    bool Confirm(string message, string title);
}
