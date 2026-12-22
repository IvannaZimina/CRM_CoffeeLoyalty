using System;
using System.Globalization;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Helpers;

namespace CoffeeLoyalty.WPF.ViewModels;

// Edits a detached draft. Persistence remains in CustomersViewModel and Core.
public sealed class CustomerDialogViewModel : ViewModelBase
{
    private static readonly string[] BirthDateFormats =
        ["d.M.yyyy", "dd.M.yyyy", "d.MM.yyyy", "dd.MM.yyyy"];

    private string _customerName;
    private string _birthDateText;
    private string? _errorMessage;

    public CustomerDialogViewModel(CustomerInput? initial)
    {
        IsNewCustomer = initial is null;
        _customerName = initial?.CustomerName ?? string.Empty;
        _birthDateText = initial?.BirthDate?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
            ?? string.Empty;
    }

    public bool IsNewCustomer { get; }

    public string Title => IsNewCustomer
        ? CoreResources.TitleNewCustomer
        : CoreResources.TitleEditCustomer;

    public string SaveCaption => IsNewCustomer
        ? CoreResources.BtnRegisterIssueCard
        : CoreResources.BtnSave;

    public string CustomerName
    {
        get => _customerName;
        set
        {
            if (SetProperty(ref _customerName, value ?? string.Empty))
                ClearFeedback();
        }
    }

    // Preserve raw text so malformed or incomplete dates cannot become a silent null.
    public string BirthDateText
    {
        get => _birthDateText;
        set
        {
            if (SetProperty(ref _birthDateText, value ?? string.Empty))
            {
                ClearFeedback();
                OnPropertyChanged(nameof(CalendarDate));
                OnPropertyChanged(nameof(CalendarDisplayDate));
            }
        }
    }

    public DateTime LatestBirthDate => DateTime.Today;

    public DateTime? CalendarDate
    {
        get => TryParseBirthDate(out var date) && date <= DateOnly.FromDateTime(DateTime.Today)
            ? date.ToDateTime(TimeOnly.MinValue)
            : null;
        set
        {
            // Clearing a Calendar selection must not silently erase manually entered text.
            if (value is DateTime date)
                BirthDateText = date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        }
    }

    public DateTime CalendarDisplayDate => CalendarDate ?? DateTime.Today;

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public CustomerInput? AcceptedInput { get; private set; }

    public bool TryAccept()
    {
        AcceptedInput = null;

        if (string.IsNullOrWhiteSpace(CustomerName))
        {
            ErrorMessage = CoreResources.ValCustomerNameRequired;
            return false;
        }

        DateOnly? birthDate = null;
        if (!string.IsNullOrWhiteSpace(BirthDateText))
        {
            if (!TryParseBirthDate(out var parsed))
            {
                ErrorMessage = CoreResources.ValCustomerBirthDateInvalid;
                return false;
            }

            if (parsed > DateOnly.FromDateTime(DateTime.Today))
            {
                ErrorMessage = CoreResources.ValCustomerBirthDateFuture;
                return false;
            }

            birthDate = parsed;
        }

        ErrorMessage = null;
        AcceptedInput = new CustomerInput(CustomerName.Trim(), birthDate);
        return true;
    }

    private bool TryParseBirthDate(out DateOnly date) =>
        DateOnly.TryParseExact(BirthDateText.Trim(), BirthDateFormats,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private void ClearFeedback()
    {
        AcceptedInput = null;
        ErrorMessage = null;
    }
}
