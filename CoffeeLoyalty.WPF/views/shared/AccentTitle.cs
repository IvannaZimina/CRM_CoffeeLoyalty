using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace CoffeeLoyalty.WPF.Views;

// Uses the existing complete resource title and accents its final word.
public sealed class AccentTitle : TextBlock
{
    private const double AccentScale = 1.35;
    private Run? _accent;

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(
            nameof(Title),
            typeof(string),
            typeof(AccentTitle),
            new PropertyMetadata(string.Empty, OnTitleChanged));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    static AccentTitle()
    {
        FontSizeProperty.OverrideMetadata(
            typeof(AccentTitle),
            new FrameworkPropertyMetadata(OnFontSizeChanged));
    }

    private static void OnFontSizeChanged(
        DependencyObject sender,
        DependencyPropertyChangedEventArgs e)
    {
        var heading = (AccentTitle)sender;

        if (heading._accent is not null)
        {
            heading._accent.FontSize =
                heading.FontSize * AccentScale;
        }
    }

    private static void OnTitleChanged(
        DependencyObject sender,
        DependencyPropertyChangedEventArgs e)
    {
        var heading = (AccentTitle)sender;
        var title = (e.NewValue as string ?? string.Empty).Trim();

        heading._accent = null;
        heading.Inlines.Clear();

        if (title.Length == 0)
            return;

        int separator = title.LastIndexOf(' ');

        if (separator >= 0)
            heading.Inlines.Add(new Run(title[..(separator + 1)]));

        var accent = new Run(title[(separator + 1)..])
        {
            FontStyle = FontStyles.Italic,
            FontWeight = FontWeights.SemiBold,
            FontSize = heading.FontSize * AccentScale
        };

        accent.SetResourceReference(
            TextElement.FontFamilyProperty, "HeadingAccentFont");

        accent.SetResourceReference(
            TextElement.ForegroundProperty, "HeadingAccentBrush");

        heading._accent = accent;
        heading.Inlines.Add(accent);
    }
}