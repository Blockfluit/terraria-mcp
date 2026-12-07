using LlmPlayer.Core.Inventory;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class NearLiquidTests
{
    [Fact]
    public void Box_MatchesVanillaAdjTiles()
    {
        // stand row 100 (feet on row 99): rows 97 (head) .. 102, columns cx±4
        Assert.True(NearLiquid.InBox(54, 97, 50, 100));
        Assert.True(NearLiquid.InBox(46, 102, 50, 100));
        Assert.False(NearLiquid.InBox(55, 100, 50, 100));
        Assert.False(NearLiquid.InBox(50, 96, 50, 100));
        Assert.False(NearLiquid.InBox(50, 103, 50, 100));
    }

    [Fact]
    public void Hint_NamesShallowTraceAndNearestPool()
    {
        int? At(int x, int y) => (x, y) switch
        {
            (52, 100) => 90,              // 2-tile trace on the platform beside us
            (53, 100) => 60,
            (70, 110) => 255,             // a pool 20+ tiles away
            (71, 110) => 255,
            _ when x == 80 => null,       // unseen column (a hidden pool must not show)
            _ => 0,
        };
        string h = NearLiquid.Hint("water", 50, 100, At);
        Assert.Contains("more than 200/255 full or a Sink", h);
        Assert.Contains("nearest full enough seen: (70,110), 22 tiles away", h);
        Assert.Contains("too shallow here: (52,100) 90/255", h);
    }

    [Fact]
    public void Hint_NoneSeen()
    {
        Assert.Contains("no full enough lava seen", NearLiquid.Hint("lava", 0, 0, (_, _) => 0));
    }
}

public class DigJunkStackCapTests
{
    [Fact]
    public void Excess_CapsGrowthNotWhatWasCarried()
    {
        var sand = new ItemWorth("Ebonsand Block");
        Assert.Equal(0, DigJunk.Excess(sand, 200, 250, 0));
        Assert.Equal(3, DigJunk.Excess(sand, 249, 253, 0));    // grew past 250
        Assert.Equal(5, DigJunk.Excess(sand, 900, 905, 900));  // a stack brought along stays 900
        Assert.Equal(0, DigJunk.Excess(sand, 100, 101, 755));  // bridging used it down: dug blocks refill the player's stock
        Assert.Equal(1, DigJunk.Excess(sand, 755, 756, 755));  // back at the start amount: the rest goes
        Assert.Equal(2, DigJunk.Excess(new ItemWorth("Cobweb"), 100, 102, 0));
        Assert.Equal(0, DigJunk.Excess(new ItemWorth("Iron Ore"), 999, 1200, 0)); // not junk
    }
}
