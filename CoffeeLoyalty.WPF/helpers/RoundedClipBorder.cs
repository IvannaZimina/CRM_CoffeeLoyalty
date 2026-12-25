using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CoffeeLoyalty.WPF.Helpers;

/// <summary>Clips table chrome to rounded outer and inner shapes, including after resizing.</summary>
public sealed class RoundedClipBorder : Border
{
    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        // Table frames use one uniform corner radius, border thickness and padding.
        UpdateClip(this, size, CornerRadius.TopLeft);

        if (Child is UIElement child)
        {
            // The child meets the inner edge of the border, without covering its
            // corner stroke or needing a white padding gap around the table.
            // WPF Border's inner radius is the corner radius minus half its stroke.
            var innerRadius = CornerRadius.TopLeft - BorderThickness.Left / 2 - Padding.Left;
            UpdateClip(child, child.RenderSize, innerRadius);
        }

        return size;
    }

    private static void UpdateClip(UIElement element, Size size, double cornerRadius)
    {
        var radius = Math.Max(0, Math.Min(cornerRadius, Math.Min(size.Width, size.Height) / 2));
        var bounds = new Rect(new Point(0, 0), size);
        if (element.Clip is not RectangleGeometry geometry ||
            geometry.Rect != bounds || geometry.RadiusX != radius || geometry.RadiusY != radius)
        {
            var clip = new RectangleGeometry(bounds, radius, radius);
            clip.Freeze();
            element.Clip = clip;
        }
    }
}
