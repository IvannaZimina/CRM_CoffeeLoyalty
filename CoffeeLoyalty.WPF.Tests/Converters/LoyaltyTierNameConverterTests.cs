using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Converters;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.Converters;

public sealed class LoyaltyTierNameConverterTests
{
    private readonly LoyaltyTierNameConverter _converter = new();

    private string Display(params object[] values) =>
        Assert.IsType<string>(_converter.Convert(values, typeof(string), null!, CultureInfo.InvariantCulture));

    [Fact]
    public void SameIdUsesTheCurrentNameIncludingCustomTiers()
    {
        Assert.Equal("Gold", Display(97, new Dictionary<int, string> { [97] = "Gold" }));
        Assert.Equal("Local club", Display(97, new Dictionary<int, string> { [97] = "Local club" }));
    }

    [Fact]
    public void UnknownBlankAndUnboundValuesNeverExposeIds()
    {
        var names = new Dictionary<int, string> { [12] = "  " };
        Assert.Equal(CoreResources.StatusUnavailable, Display(11, names));
        Assert.Equal(CoreResources.StatusUnavailable, Display(12, names));
        Assert.Equal(CoreResources.StatusUnavailable, Display(12, null!));
        Assert.Equal(CoreResources.StatusUnavailable, Display(DependencyProperty.UnsetValue, names));
    }

    [Fact]
    public void BadgeDoesNotWriteToTheCustomerOrLookup()
    {
        var values = _converter.ConvertBack("Gold", new[] { typeof(int), typeof(object) },
            null!, CultureInfo.InvariantCulture);

        Assert.Equal(2, values.Length);
        Assert.All(values, value => Assert.Same(Binding.DoNothing, value));
    }
}
