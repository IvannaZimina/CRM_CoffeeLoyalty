using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace CoffeeLoyalty.WPF.Converters;

public sealed class LoyaltyCardPatternConverter : IMultiValueConverter
{
    public Brush Ink { get; set; } = Brushes.Transparent;

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length != 2 || values[0] is not string name ||
            string.IsNullOrWhiteSpace(name) || values[1] is not int cardId || cardId <= 0)
        {
            return Brushes.Transparent;
        }

        // Draw the current cardholder's details into a reusable, subtle vector tile.
        var text = new FormattedText(
            $"{name.Trim()} #{cardId.ToString(CultureInfo.InvariantCulture)} · ",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            10,
            Brushes.Black,
            1.0);

        var step = Math.Ceiling(text.WidthIncludingTrailingWhitespace) + 3;
        var rowHeight = Math.Ceiling(text.Height) + 3;

        var tile = new Rect(0, 0, step, rowHeight * 2);

        var drawing = new DrawingGroup
        {
            ClipGeometry = new RectangleGeometry(tile)
        };

        var ink = Ink.CloneCurrentValue();

        drawing.Children.Add(new GeometryDrawing(
            Brushes.Transparent, null, new RectangleGeometry(tile)));

        // First row.
        drawing.Children.Add(new GeometryDrawing(
            ink, null, text.BuildGeometry(new Point(0, 0))));

        // Second row with a half-width offset.
        drawing.Children.Add(new GeometryDrawing(
            ink, null, text.BuildGeometry(new Point(-step / 2, rowHeight))));

        drawing.Children.Add(new GeometryDrawing(
            ink, null, text.BuildGeometry(new Point(step / 2, rowHeight))));

        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = tile,
            Viewbox = tile,
            Stretch = Stretch.Fill,
            Transform = new RotateTransform(-28)
        };
        brush.Freeze();
        return brush;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
