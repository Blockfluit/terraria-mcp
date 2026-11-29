using LlmPlayer.Core.Build;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class BridgeCorridorTests
{
    [Fact]
    public void Mines_the_known_terrain_above_the_row_and_a_hot_row_tile_never_protected_ones()
    {
        // Row 5; a hill at x=3 (rows 2..5), a protected block above x=4, hellstone in the row at x=6.
        var g = new GridBuilder(10, 8).Fill(3, 2, 3, 5, '#').Put(4, 3, 'P').Put(6, 5, '#').Put(7, 3, '?').Parse().Grid;
        var c3 = BridgeCorridor.Column(g, 3, 5, 3, (_, _) => false);
        Assert.Equal(new[] { new TilePoint(3, 4), new TilePoint(3, 3), new TilePoint(3, 2) }, c3.Mine);
        var c4 = BridgeCorridor.Column(g, 4, 5, 3, (_, _) => false);
        Assert.Empty(c4.Mine);
        Assert.Single(c4.Protected);
        var c6 = BridgeCorridor.Column(g, 6, 5, 3, (x, y) => x == 6 && y == 5);
        Assert.True(c6.RowHot);
        Assert.Equal(new[] { new TilePoint(6, 5) }, c6.Mine);
        Assert.Empty(BridgeCorridor.Column(g, 7, 5, 3, (_, _) => false).Mine); // unknown: not yet
        Assert.Empty(BridgeCorridor.Column(g, 3, 5, 0, (_, _) => true).Mine); // off
    }

    [Fact]
    public void Columns_up_to_the_target_in_walking_order()
    {
        Assert.Equal(new[] { 10, 11, 12 }, BridgeCorridor.ColumnsUpTo(null, 10, 12));
        Assert.Equal(new[] { 13, 14 }, BridgeCorridor.ColumnsUpTo(12, 10, 14));
        Assert.Equal(new[] { 9, 8 }, BridgeCorridor.ColumnsUpTo(10, 10, 8));
        Assert.Empty(BridgeCorridor.ColumnsUpTo(14, 10, 14));
    }
}
