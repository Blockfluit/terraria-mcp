using LlmPlayer.Core.Build;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Hellbridge build (engine scenario 42): knocked off the bridge's tip into the lava. Over lava or a deadly drop the
/// stand keeps <see cref="BridgeTip.Margin"/> finished tiles between the body and the tile being placed.
/// </summary>
public class BridgeTipTests
{
    private static readonly ReachSpec Vanilla = new(5, 4, 0);

    /// <summary>Shore x 0..9 (rock from row 10 down), a one-row bridge on row 10 from x 10 to <paramref name="tipX"/>,
    /// open air below it, then lava from row 32 (or rock there with <paramref name="lava"/> false).</summary>
    private static ArrayTileGrid Scene(int tipX, bool lava = true, int floorRow = 32)
    {
        var b = new GridBuilder(60, 40).Fill(0, 10, 9, 39, '#').Fill(10, 10, tipX, 10, '#');
        b.Fill(10, floorRow, 59, 39, lava ? 'L' : '#');
        return b.Parse().Grid;
    }

    [Fact]
    public void Dangerous_OverLava_YesOverTheShore_No()
    {
        var g = Scene(20);
        Assert.True(BridgeTip.Dangerous(g, 21, 10, safeFall: 20));
        Assert.False(BridgeTip.Dangerous(g, 5, 10, safeFall: 20));
    }

    [Fact]
    public void Dangerous_RockFarBelow_DependsOnTheSafeFall()
    {
        var g = Scene(20, lava: false, floorRow: 25);
        Assert.False(BridgeTip.Dangerous(g, 21, 10, safeFall: 20)); // 14 rows of air: survivable
        Assert.True(BridgeTip.Dangerous(g, 21, 10, safeFall: 10));
    }

    [Fact]
    public void Gap_CountsTilesBetweenBodyAndTarget()
    {
        Assert.Equal(2, BridgeTip.Gap(new TilePoint(17, 9), new TilePoint(21, 10)));
        Assert.Equal(0, BridgeTip.Gap(new TilePoint(19, 9), new TilePoint(21, 10)));
        Assert.Equal(-1, BridgeTip.Gap(new TilePoint(20, 9), new TilePoint(21, 10)));
        Assert.Equal(2, BridgeTip.Gap(new TilePoint(13, 9), new TilePoint(10, 10)));
    }

    [Fact]
    public void BestStand_WithoutMargin_StandsAtTheTip_WithMargin_KeepsTwoTilesAhead()
    {
        var g = Scene(20);
        var target = new TilePoint(21, 10);
        var upcoming = Enumerable.Range(21, 10).Select(x => new TilePoint(x, 10)).ToList();
        var plain = PlatformPlan.BestStand(g, new TilePoint(19, 9), upcoming, Vanilla, solid: true);
        Assert.NotNull(plain);
        Assert.True(BridgeTip.Gap(plain!.Value, target) < BridgeTip.Margin, $"plain stand {plain}");

        var safe = PlatformPlan.BestStand(g, new TilePoint(19, 9), upcoming, Vanilla, solid: true, minGap: BridgeTip.Margin);
        Assert.NotNull(safe);
        Assert.True(BridgeTip.Gap(safe!.Value, target) >= BridgeTip.Margin, $"safe stand {safe}");
        Assert.Equal(9, safe.Value.Y); // on the bridge, still in reach of the target
        Assert.True(Gather.Reach.FromStand(safe.Value, target, Vanilla, 1f));
    }

    [Fact]
    public void BestStand_WithMargin_BuildingLeftward_MirrorsIt()
    {
        // Mirror: shore on the right, bridge growing to the left.
        var b = new GridBuilder(60, 40).Fill(50, 10, 59, 39, '#').Fill(40, 10, 49, 10, '#').Fill(0, 32, 49, 39, 'L');
        var g = b.Parse().Grid;
        var target = new TilePoint(39, 10);
        var upcoming = Enumerable.Range(30, 10).Reverse().Select(x => new TilePoint(x, 10)).ToList();
        var safe = PlatformPlan.BestStand(g, new TilePoint(40, 9), upcoming, Vanilla, solid: true, minGap: BridgeTip.Margin);
        Assert.NotNull(safe);
        Assert.True(BridgeTip.Gap(safe!.Value, target) >= BridgeTip.Margin, $"safe stand {safe}");
    }

    [Fact]
    public void BestStand_WithMargin_NoBridgeYet_Null()
    {
        // The first tile off a one-tile-wide pillar: no stand keeps a tile between the body and the target (the task
        // then places from where it is).
        var b = new GridBuilder(40, 40).Fill(9, 10, 9, 39, '#').Fill(10, 32, 39, 39, 'L');
        var g = b.Parse().Grid;
        var safe = PlatformPlan.BestStand(g, new TilePoint(8, 9), new[] { new TilePoint(10, 10) }, Vanilla, solid: true,
            minGap: BridgeTip.Margin);
        Assert.Null(safe);
    }
}


public class VoodooGuardSpreadTests
{
    [Fact]
    public void DemonOverAOneWideBridge_OverALavaSea_HoldsFire()
    {
        // Bridge row 10 (x 0..39), lava from row 30; the demon at x 20 above the bridge.
        var g = new GridBuilder(40, 40).Fill(0, 10, 39, 10, '#').Fill(0, 30, 39, 39, 'L').Fill(0, 11, 39, 29, '.').Parse().Grid;
        // The bridge is solid under every column: the single-column check says "safe" ...
        Assert.False(LlmPlayer.Core.Combat.VoodooGuard.LavaBelow(g, 20, 5, drift: 0));
        // ... but the doll lands on a 1-wide row of stone over lava: the rows under the bridge are what matter? No:
        // the first non-air tile is the bridge everywhere here, so this stays safe. A 1-wide gap in reach is not.
        var g2 = new GridBuilder(40, 40).Fill(0, 10, 39, 10, '#').Put(23, 10, '.').Fill(0, 30, 39, 39, 'L').Parse().Grid;
        Assert.True(LlmPlayer.Core.Combat.VoodooGuard.LavaBelow(g2, 20, 5));
        Assert.False(LlmPlayer.Core.Combat.VoodooGuard.LavaBelow(g, 20, 5));
    }

    [Fact]
    public void DemonNearTheBridgesEdge_HoldsFire()
    {
        var g = new GridBuilder(40, 40).Fill(0, 10, 20, 10, '#').Fill(0, 30, 39, 39, 'L').Parse().Grid;
        Assert.False(LlmPlayer.Core.Combat.VoodooGuard.LavaBelow(g, 18, 5, drift: 0));
        Assert.True(LlmPlayer.Core.Combat.VoodooGuard.LavaBelow(g, 18, 5));
    }
}
