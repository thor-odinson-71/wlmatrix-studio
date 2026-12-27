using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class TileLayoutTests
{
    [Fact]
    public void SevenTilesFillPairedRowsAndLastTileSpans()
    {
        var rows = TileLayout.Plan(7, 1800);
        Assert.Equal(4, rows.Count);
        Assert.Equal(new TileRow(0, 2, 892), rows[0]);
        Assert.Equal(new TileRow(2, 2, 892), rows[1]);
        Assert.Equal(new TileRow(4, 2, 892), rows[2]);
        Assert.Equal(new TileRow(6, 1, 1800), rows[3]);
    }

    [Fact]
    public void EightTilesFillFourRows()
    {
        var rows = TileLayout.Plan(8, 1800);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.Equal(2, row.Count));
    }

    [Fact]
    public void NarrowWindowUsesFullWidth()
    {
        var rows = TileLayout.Plan(4, 800);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.Equal(800d, row.Width));
    }

    [Fact]
    public void SingleTileAlwaysFillsWidth()
        => Assert.Equal(new TileRow(0, 1, 1200), Assert.Single(TileLayout.Plan(1, 1200)));

    [Fact]
    public void EmptyLayoutHasNoRows() => Assert.Empty(TileLayout.Plan(0, 1000));

    [Fact]
    public void ExactThresholdFitsTwoMinimumWidthTiles()
    {
        double threshold = 2 * TileLayout.MinimumColumnWidth + TileLayout.Gap;
        var row = Assert.Single(TileLayout.Plan(2, threshold));
        Assert.Equal(TileLayout.MinimumColumnWidth, row.Width);
        Assert.Equal(2, row.Count);
    }

    [Fact]
    public void InfiniteMeasureWidthUsesFiniteFallback()
    {
        var row = Assert.Single(TileLayout.Plan(1, double.PositiveInfinity));
        Assert.Equal(TileLayout.UnconstrainedWidth, row.Width);
    }

    [Fact]
    public void NegativeCountIsRejected()
        => Assert.Throws<ArgumentOutOfRangeException>(() => TileLayout.Plan(-1, 1000));
}
