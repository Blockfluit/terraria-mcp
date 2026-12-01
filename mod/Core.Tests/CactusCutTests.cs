using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class CactusCutTests
{
    private static Func<int, int, bool> IsCactus(ITileGrid g) => (x, y) => g.Get(x, y).IsCactus;

    [Fact]
    public void CactusInDeepPit_CutAboveTheRim()
    {
        // Seen in game: a cactus in a 3-deep, 3-wide sand pit; its base (7,8) is out of a weak axe's reach from the rim
        // and nobody fits in the pit beside it, so chop_tree failed. A segment above the rim is in reach.
        var (g, m) = ArrayTileGrid.Parse(
            "...............",
            ".......Y.......",
            ".......Y.......",
            ".......Y.......",
            ".......Y.......",
            "S......Y.......",
            "######.Y.######",
            "######.Y.######",
            "######.Y.######",
            "###############");
        var reach = ReachSpec.WeakTool;
        var col = CactusCut.Column(IsCactus(g), new TilePoint(7, 8));
        Assert.Equal(8, col.Count);
        var bs = StandFinder.Best(g, m['S'], new TilePoint(7, 8), reach, margin: 0f);
        Assert.True(bs == null, $"stand {bs}");
        var cut = CactusCut.LowestReachable(g, m['S'], col, reach);
        Assert.NotNull(cut);
        Assert.Equal(7, cut!.Value.X);
        Assert.True(cut.Value.Y < 8 && cut.Value.Y >= 5, $"cut at {cut}");
        // Tried segments are skipped: the next one up.
        var next = CactusCut.LowestReachable(g, m['S'], col, reach, new HashSet<TilePoint> { cut.Value });
        Assert.Equal(new TilePoint(7, cut.Value.Y - 1), next);
    }

    [Fact]
    public void CactusOnFlatGround_CutAtTheBase()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "...............",
            ".......Y.......",
            ".......Y.......",
            "S......Y.......",
            "###############");
        var col = CactusCut.Column(IsCactus(g), new TilePoint(7, 3));
        Assert.Equal(new TilePoint(7, 3), CactusCut.LowestReachable(g, m['S'], col, ReachSpec.WeakTool));
    }
}
