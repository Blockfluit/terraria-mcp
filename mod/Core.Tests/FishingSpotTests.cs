using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>fish: a dry shore stand next to the pool and a surface cell a few tiles out to cast at.</summary>
public class FishingSpotTests
{
    private static readonly string[] Pond =
    {
        "....................",
        "....................",
        "....................",
        "###~~~~~~~~~~~~#####",
        "###~~~~~~~~~~~~#####",
        "####################",
    };

    [Fact]
    public void StandsOnTheNearShoreAndCastsIntoTheWater()
    {
        var (g, _) = ArrayTileGrid.Parse(Pond);
        var pool = LiquidBody.Measure(g, new TilePoint(5, 3))!;
        var spot = FishingSpot.Pick(g, pool, from: new TilePoint(0, 2));
        Assert.NotNull(spot);
        var (stand, aim) = spot!.Value;
        Assert.Equal(2, stand.Y);           // on the bank, not in the water
        Assert.True(stand.X + 1 < 3);      // body left of the first water column
        Assert.Equal(3, aim.Y);            // the surface row
        Assert.InRange(aim.X, 4, 8);       // a few tiles out
    }

    // Seen in instance 0 (a cavern lake): the stand on a rock ledge over the water aimed under the ledge, and the bobber
    // landed on the rock three times. The aim must be open water the bobber can fly to.
    private static readonly string[] LedgeLake =
    {
        "################################################",
        "................................................",
        "................................................",
        "................................................",
        "................................................",
        "................................................",
        "#################################..........#####",
        "##################~~~~~~~~~~~~~~~~~~~~~~~~~#####",
        "##################~~~~~~~~~~~~~~~~~~~~~~~~~#####",
        "##################~~~~~~~~~~~~~~~~~~~~~~~~~#####",
        "##################~~~~~~~~~~~~~~~~~~~~~~~~~#####",
        "################################################",
    };

    [Fact]
    public void AimsAtOpenWaterNotUnderALedge()
    {
        var (g, _) = ArrayTileGrid.Parse(LedgeLake);
        var pool = LiquidBody.Measure(g, new TilePoint(20, 8))!;
        var (stand, aim) = FishingSpot.Pick(g, pool, from: new TilePoint(4, 5))!.Value;
        Assert.Equal(7, aim.Y);
        Assert.True(aim.X >= 33, $"aim {aim}");                 // open water past the ledge (x 18..32)
        Assert.True(stand.X >= 26 && stand.Y == 5, $"stand {stand}"); // out on the ledge, near its end
    }

    [Fact]
    public void GivenPointPicksTheStandNearIt()
    {
        var (g, _) = ArrayTileGrid.Parse(Pond);
        var pool = LiquidBody.Measure(g, new TilePoint(5, 3))!;
        var (stand, _) = FishingSpot.Pick(g, pool, from: new TilePoint(19, 2))!.Value;
        Assert.True(stand.X >= 15, $"stand {stand}"); // the far bank, not the near one
    }

    [Fact]
    public void NoDryStandNoSpot()
    {
        var (g, _) = ArrayTileGrid.Parse("~~~~~", "~~~~~", "~~~~~", "#####");
        Assert.Null(FishingSpot.Pick(g, LiquidBody.Measure(g, new TilePoint(2, 1))!, new TilePoint(0, 0)));
    }

    // Seen in instance 0: an aim near the stand got 0 bites in 27 casts, one further out in the same lake 14 catches.
    // Vanilla counts the bobber row's run of water and the columns below it: the near pocket (x 4..7, joined to the
    // lake only below a rock shelf) counts 4 wide x 3 deep = 12, the open lake 20 x 6 = 120.
    private static readonly string[] NeckLake =
    {
        "..............................",
        "..............................",
        "..............................",
        "###~~~~####~~~~~~~~~~~~~~~~~~~~#",
        "###~~~~####~~~~~~~~~~~~~~~~~~~~#",
        "###~~~~~~~~~~~~~~~~~~~~~~~~~~~~#",
        "#######~~~~~~~~~~~~~~~~~~~~~~~~#",
        "#######~~~~~~~~~~~~~~~~~~~~~~~~#",
        "#######~~~~~~~~~~~~~~~~~~~~~~~~#",
        "################################",
    };

    [Fact]
    public void CountsWaterLikeVanilla_AndAimsWhereItIsEnough()
    {
        var (g, _) = ArrayTileGrid.Parse(NeckLake);
        Assert.Equal(12, FishingSpot.PondCount(g, new TilePoint(5, 3), out bool open));
        Assert.False(open);
        Assert.Equal(20 * 6, FishingSpot.PondCount(g, new TilePoint(15, 3)));
        var pool = LiquidBody.Measure(g, new TilePoint(5, 3), 2000)!;
        Assert.True(pool.Tiles >= 75); // the connected body is big enough; the near throw is not
        var (_, aim, water) = FishingSpot.PickCounted(g, pool, from: new TilePoint(0, 2))!.Value;
        Assert.True(aim.X >= 11, $"aim {aim}");
        Assert.True(water >= FishingSpot.MinWater, $"water {water}");
    }
}
