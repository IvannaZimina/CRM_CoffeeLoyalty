using System.Collections.Generic;
using CoffeeLoyalty.Core.Models;

namespace CoffeeLoyalty.WPF.Helpers;

// Presentation-only contract for drink editor dialogs.
// Keeps DrinksViewModel independent of WPF windows.
public interface IDrinkDialogService
{
    // Null initialDrink means creation mode.
    // A null return value means the dialog was cancelled.

    Drink? ShowEditor(
        Drink? initialDrink,
        IReadOnlyList<string> availableDrinkTypes);

    // Returns true only after explicit user confirmation.

    bool Confirm(
        string message,
        string title);
}