using Avalonia;
using Avalonia.Controls;
using MatrixStudio.Core;

namespace MatrixStudio.Desktop.Controls;

/// <summary>One shared tile flow, rather than two independent vertical stacks.</summary>
public sealed class ResponsiveTilePanel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? Math.Max(0, availableSize.Width) : TileLayout.UnconstrainedWidth;
        var tiles = Children.Where(c => c.IsVisible).ToArray();
        double height = 0;
        foreach (var row in TileLayout.Plan(tiles.Length, width))
        {
            double rowHeight = 0;
            for (int i = 0; i < row.Count; i++)
            {
                var child = tiles[row.Start + i];
                child.Measure(new Size(row.Width, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }
            height += rowHeight + TileLayout.Gap;
        }
        return new Size(width, Math.Max(0, height - TileLayout.Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var tiles = Children.Where(c => c.IsVisible).ToArray();
        double y = 0;
        foreach (var row in TileLayout.Plan(tiles.Length, finalSize.Width))
        {
            double height = 0;
            for (int i = 0; i < row.Count; i++)
            {
                // Normally the width is the measured width. Re-measure only if
                // the final allocation changed, as can happen with a scrollbar.
                var child = tiles[row.Start + i];
                child.Measure(new Size(row.Width, double.PositiveInfinity));
                height = Math.Max(height, child.DesiredSize.Height);
            }
            for (int i = 0; i < row.Count; i++)
                tiles[row.Start + i].Arrange(new Rect(i * (row.Width + TileLayout.Gap), y, row.Width, height));
            y += height + TileLayout.Gap;
        }
        return finalSize;
    }
}
