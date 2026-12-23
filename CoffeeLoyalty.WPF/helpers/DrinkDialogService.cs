using System.Collections.Generic;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.WPF.ViewModels;
using CoffeeLoyalty.WPF.Views;

namespace CoffeeLoyalty.WPF.Helpers;

// Creates an independent modal drink editor
// for each creation or editing operation.

public sealed class DrinkDialogService : IDrinkDialogService
{
    public Drink? ShowEditor(
        Drink? initialDrink,
        IReadOnlyList<string> availableDrinkTypes)
    {
        var viewModel = new DrinkDialogViewModel(
            initialDrink,
            availableDrinkTypes);

        var dialog = new DrinkDialogWindow(
            viewModel);

        // Reuse the existing shared modal
        // presentation helper.

        bool? result =
            DialogHelper.ShowModalDialog(dialog);

        // Closing or cancelling an editor
        // must never return accepted data.

        return result == true
            ? viewModel.AcceptedDrink
            : null;
    }

    public bool Confirm(
        string message,
        string title)
    {
        return DialogHelper.Confirm(
            message,
            title);
    }
}