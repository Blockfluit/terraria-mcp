using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Coins in a small lava pool: no pickup goes in after them, and a task that keeps walking in is stopped.</summary>
public class LavaLootTests
{
    [Fact]
    public void DropInOverOrBesideLava_IsSkipped_DropAwayFromItIsNot()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "........",
            "#.LL####",
            "#LLL####",
            "########");
        Assert.True(DropRules.InLava(g, 2, 1));  // in the pool
        Assert.True(DropRules.InLava(g, 1, 0));  // over it
        Assert.True(DropRules.InLava(g, 4, 0));  // on the rim
        Assert.False(DropRules.InLava(g, 6, 0)); // two tiles off
        Assert.Equal("Gold Coin x3 lies in or next to lava at (2,1): skipped (no lava immunity)", DropRules.LavaSkip("Gold Coin", 3, 2, 1));
    }

    [Fact]
    public void ThirdEntryForSameTaskAtSamePool_StopsIt()
    {
        var gd = new LavaLoopGuard();
        var task = new object();
        var at = new TilePoint(10, 10);
        long t = 0;
        Assert.False(gd.OnInLava(task, at, t));
        Assert.False(gd.OnInLava(task, at, t + 30)); // still the same entry (bobbing at the surface)
        Assert.False(gd.OnInLava(task, at, t += 300)); // after climb-out 1
        Assert.True(gd.OnInLava(task, at, t += 300));  // after climb-out 2: stop
        Assert.False(gd.OnInLava(new object(), at, t += 300)); // another task starts over
        Assert.False(gd.OnInLava(null, at, t += 300));
    }
}
