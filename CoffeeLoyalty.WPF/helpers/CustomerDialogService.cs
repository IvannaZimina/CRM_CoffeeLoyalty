using CoffeeLoyalty.WPF.ViewModels;
using CoffeeLoyalty.WPF.Views;

namespace CoffeeLoyalty.WPF.Helpers;

// Creates a fresh modal editor for every operation.
public sealed class CustomerDialogService : ICustomerDialogService
{
    public CustomerInput? ShowEditor(CustomerInput? initial)
    {
        var viewModel = new CustomerDialogViewModel(initial);
        var dialog = new CustomerDialogWindow(viewModel);

        return DialogHelper.ShowModalDialog(dialog) == true
            ? viewModel.AcceptedInput
            : null;
    }

    public bool Confirm(string message, string title) =>
        DialogHelper.Confirm(message, title);
}
