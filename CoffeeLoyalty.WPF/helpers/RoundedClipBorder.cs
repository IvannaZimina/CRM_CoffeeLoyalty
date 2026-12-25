using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CoffeeLoyalty.WPF.Helpers;

/// <summary>Clips table chrome and children to the outer rounded shape, including after resizing.</summary>
public sealed class RoundedClipBorder : Border
{
    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        // Table frames use one uniform corner radius.
        var radius = Math.Min(CornerRadius.TopLeft, Math.Min(size.Width, size.Height) / 2);
        var bounds = new Rect(new Point(0, 0), size);
        if (Clip is not RectangleGeometry geometry ||
            geometry.Rect != bounds || geometry.RadiusX != radius || geometry.RadiusY != radius)
        {
            var clip = new RectangleGeometry(bounds, radius, radius);
            clip.Freeze();
            Clip = clip;
        }
        return size;
    }
}
