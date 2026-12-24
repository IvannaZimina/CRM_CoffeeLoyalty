using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CoffeeLoyalty.WPF.Converters;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.Converters;

public sealed class AuditLocalTimeConverterTests
{
    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)]
    public void UtcAndLegacyTimestampsAreDisplayedInLocalTime(DateTimeKind kind)
    {
        var utc = new DateTime(2026, 1, 15, 23, 45, 59, DateTimeKind.Utc);
        var original = DateTime.SpecifyKind(utc, kind);
        var actual = Assert.IsType<DateTime>(new AuditLocalTimeConverter().Convert(
            original, typeof(DateTime), null!, CultureInfo.InvariantCulture));

        Assert.Equal(utc.ToLocalTime(), actual);
        Assert.Equal(DateTimeKind.Local, actual.Kind);
    }

    [Fact]
    public void LocalTimestampIsNotShiftedAgain()
    {
        var local = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Local);
        Assert.Equal(local, Assert.IsType<DateTime>(new AuditLocalTimeConverter().Convert(
            local, typeof(DateTime), null!, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void InvalidInputAndConvertBackDoNotWriteData()
    {
        var converter = new AuditLocalTimeConverter();
        Assert.Same(DependencyProperty.UnsetValue,
            converter.Convert("invalid", typeof(DateTime), null!, CultureInfo.InvariantCulture));
        Assert.Same(Binding.DoNothing,
            converter.ConvertBack(DateTime.Now, typeof(DateTime), null!, CultureInfo.InvariantCulture));
    }
}
