using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CoffeeLoyalty.Core.Models;
using CoffeeLoyalty.Core.resources;

namespace CoffeeLoyalty.WPF.ViewModels;

// Maintains detached editable drink data.
// Persistence remains in DrinksViewModel and Core.
public sealed class DrinkDialogViewModel : ViewModelBase
{
    // ==========================================
    // BACKING FIELDS
    // ==========================================

    private readonly int _drinkId;

    private string _drinkName;

    private string _drinkType;

    private string _priceText;

    private bool _isActive;

    private string? _drinkImageLink;

    private string? _errorMessage;

    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public DrinkDialogViewModel(
        Drink? initialDrink = null,
        IEnumerable<string>? availableDrinkTypes = null)
    {
        IsNewDrink = initialDrink is null;

        _drinkId = initialDrink?.Id ?? 0;

        _drinkName =
            initialDrink?.DrinkName ?? string.Empty;

        _drinkType =
            initialDrink?.DrinkType ?? string.Empty;

        _priceText = initialDrink is null
            ? string.Empty
            : initialDrink.DrinkPrice.ToString(
                "0.00##########################",
                CultureInfo.InvariantCulture);

        _isActive = initialDrink?.IsActive ?? true;

        _drinkImageLink = initialDrink?.DrinkImageLink;

        // Build an independent list of existing drink types.
        // Preserve the original type when editing a drink.

        var types = (availableDrinkTypes
                     ?? Enumerable.Empty<string>())
            .Where(type => !string.IsNullOrWhiteSpace(type))
            .Select(type => type.Trim())
            .ToList();

        if (!string.IsNullOrWhiteSpace(_drinkType))
        {
            types.Add(_drinkType.Trim());
        }

        AvailableDrinkTypes = Array.AsReadOnly(
            types
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(
                    type => type,
                    StringComparer.OrdinalIgnoreCase)
                .ToArray());
    }

    // ==========================================
    // DIALOG MODE
    // ==========================================

    public bool IsNewDrink { get; }

    public bool IsEditMode => !IsNewDrink;

    public int DrinkId => _drinkId;

    public string Title => IsNewDrink
        ? CoreResources.TitleNewDrink
        : CoreResources.TitleEditDrink;

    public string SaveCaption => CoreResources.BtnSave;

    // ==========================================
    // EDITABLE DRINK PROPERTIES
    // ==========================================

    public string DrinkName
    {
        get => _drinkName;

        set
        {
            if (SetProperty(
                    ref _drinkName,
                    value ?? string.Empty))
            {
                ClearFeedback();
            }
        }
    }

    public string DrinkType
    {
        get => _drinkType;

        set
        {
            if (SetProperty(
                    ref _drinkType,
                    value ?? string.Empty))
            {
                ClearFeedback();
            }
        }
    }

    // Preserve raw input instead of binding a
    // TextBox directly to a decimal value.
    // Invalid text must remain visible for correction.

    public string PriceText
    {
        get => _priceText;

        set
        {
            if (SetProperty(
                    ref _priceText,
                    value ?? string.Empty))
            {
                ClearFeedback();
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;

        set
        {
            if (SetProperty(ref _isActive, value))
            {
                ClearFeedback();
            }
        }
    }

    public string? DrinkImageLink
    {
        get => _drinkImageLink;

        set
        {
            string? normalizedValue =
                string.IsNullOrWhiteSpace(value)
                    ? null
                    : value.Trim();

            if (SetProperty(
                    ref _drinkImageLink,
                    normalizedValue))
            {
                ClearFeedback();

                OnPropertyChanged(nameof(HasImage));
            }
        }
    }

    // ==========================================
    // AVAILABLE DRINK TYPES
    // ==========================================

    public IReadOnlyList<string> AvailableDrinkTypes { get; }

    // ==========================================
    // IMAGE PRESENTATION STATE
    // ==========================================

    public bool HasImage =>
        !string.IsNullOrWhiteSpace(DrinkImageLink);

    public void RemoveImage()
    {
        DrinkImageLink = null;
    }

    // ==========================================
    // VALIDATION FEEDBACK
    // ==========================================

    public string? ErrorMessage
    {
        get => _errorMessage;

        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError =>
        !string.IsNullOrWhiteSpace(ErrorMessage);

    // ==========================================
    // ACCEPTED DIALOG DATA
    // ==========================================

    // A new detached Drink instance is created
    // only after successful form validation.

    public Drink? AcceptedDrink { get; private set; }

    // ==========================================
    // VALIDATE AND ACCEPT
    // ==========================================

    public bool TryAccept()
    {
        // Never reuse a previously accepted value
        // after another validation attempt.

        AcceptedDrink = null;

        ErrorMessage = null;

        // Validate drink name.

        if (string.IsNullOrWhiteSpace(DrinkName))
        {
            ErrorMessage =
                CoreResources.DrinkServiceNameRequired;

            return false;
        }

        // Validate drink type.

        if (string.IsNullOrWhiteSpace(DrinkType))
        {
            ErrorMessage =
                CoreResources.DrinkServiceTypeRequired;

            return false;
        }

        // Validate numeric price input.

        if (!TryParsePrice(out decimal price))
        {
            ErrorMessage =
                CoreResources.ValDrinkPriceInvalid;

            return false;
        }

        // Apply the existing positive price rule.

        if (price <= 0m)
        {
            ErrorMessage =
                CoreResources.DrinkServicePricePositive;

            return false;
        }

        // Existing drinks must retain their identity.

        if (IsEditMode && DrinkId <= 0)
        {
            ErrorMessage =
                CoreResources.DrinkServiceIdPositive;

            return false;
        }

        // Create a separate model using the existing
        // Core Drink constructor and validation rules.
        //
        // The original catalog item is never mutated.

        try
        {
            var drink = new Drink(
                drinkName: DrinkName.Trim(),
                drinkPrice: price,
                drinkType: DrinkType.Trim(),
                isActive: IsActive,
                drinkImageLink: DrinkImageLink);

            if (IsEditMode)
            {
                drink.Id = DrinkId;
            }

            AcceptedDrink = drink;

            return true;
        }
        catch (ArgumentException exception)
        {
            // Core model validation messages are
            // already provided through CoreResources.

            ErrorMessage = exception.Message;

            return false;
        }
    }

    // ==========================================
    // PRICE PARSING
    // ==========================================

    private bool TryParsePrice(out decimal price)
    {
        // Accept both decimal separators used in
        // common European and English input formats.
        //
        // Thousands separators are intentionally
        // unsupported to avoid ambiguous values.

        string normalizedPrice = PriceText
            .Trim()
            .Replace(',', '.');

        return decimal.TryParse(
            normalizedPrice,
            NumberStyles.AllowDecimalPoint |
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out price);
    }

    // ==========================================
    // FEEDBACK RESET
    // ==========================================

    private void ClearFeedback()
    {
        AcceptedDrink = null;

        ErrorMessage = null;
    }
}