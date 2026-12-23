using System.Windows;
using System.Windows.Controls;

namespace CoffeeLoyalty.WPF.Views;

// Provides consistent branding and section titles across the main application screens.
public partial class SectionHeader : UserControl
{
    public static readonly DependencyProperty SectionTitleProperty =
        DependencyProperty.Register(
            nameof(SectionTitle),
            typeof(string),
            typeof(SectionHeader),
            new PropertyMetadata(string.Empty));

    public string SectionTitle
    {
        get => (string)GetValue(SectionTitleProperty);
        set => SetValue(SectionTitleProperty, value);
    }

    public SectionHeader()
    {
        InitializeComponent();
    }
}
