namespace CoffeeLoyalty.WPF.ViewModels;

public sealed class SectionPlaceholderViewModel : ViewModelBase
{
    public SectionPlaceholderViewModel(string title)
    {
        Title = title;
    }

    public string Title { get; }
}