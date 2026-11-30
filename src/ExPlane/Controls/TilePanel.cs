using System.Windows;
using System.Windows.Controls;

namespace ExPlane.Controls;

/// <summary>Equal-width tiles in as many columns as fit, stretched to fill each row.</summary>
public sealed class TilePanel : Panel
{
    private const double MinTileWidth = 76;
    private const double Gap = 6;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 3 * (MinTileWidth + Gap) - Gap : availableSize.Width;
        var (columns, tileWidth) = Layout(width);
        foreach (UIElement child in InternalChildren) child.Measure(new Size(tileWidth, double.PositiveInfinity));

        var rows = (InternalChildren.Count + columns - 1) / columns;
        return new Size(width, rows == 0 ? 0 : rows * (RowHeight + Gap) - Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, tileWidth) = Layout(finalSize.Width);
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(new Rect(i % columns * (tileWidth + Gap), i / columns * (RowHeight + Gap),
                                                 tileWidth, RowHeight));
        }
        return finalSize;
    }

    private double RowHeight => InternalChildren.Cast<UIElement>().Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max();

    private static (int Columns, double TileWidth) Layout(double width)
    {
        var columns = Math.Max(1, (int)((width + Gap) / (MinTileWidth + Gap)));
        return (columns, Math.Max(0, (width - (columns - 1) * Gap) / columns));
    }
}
