namespace MatrixStudio.Core;

public sealed record TileRow(int Start, int Count, double Width);

/// <summary>Rows are filled in display order; the final unpaired tile spans the available width.</summary>
public static class TileLayout
{
    public const double Gap = 16;
    public const double MinimumColumnWidth = 415;
    public const double UnconstrainedWidth = 900;

    public static IReadOnlyList<TileRow> Plan(int count, double width)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (!double.IsFinite(width)) width = UnconstrainedWidth;
        width = Math.Max(0, width);
        int columns = width >= 2 * MinimumColumnWidth + Gap ? 2 : 1;
        var rows = new List<TileRow>();
        for (int i = 0; i < count;)
        {
            int inRow = Math.Min(columns, count - i);
            rows.Add(new(i, inRow, (width - (inRow - 1) * Gap) / inRow));
            i += inRow;
        }
        return rows;
    }
}
