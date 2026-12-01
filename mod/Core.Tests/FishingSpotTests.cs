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

    [Fact]
    public void NoDryStandNoSpot()
    {
        var (g, _) = ArrayTileGrid.Parse("~~~~~", "~~~~~", "~~~~~", "#####");
        Assert.Null(FishingSpot.Pick(g, LiquidBody.Measure(g, new TilePoint(2, 1))!, new TilePoint(0, 0)));
    }
}
